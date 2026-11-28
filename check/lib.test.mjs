// The one check's key logic: claimed and unclaimed files, keys over a dirty tree, passes, the
// desktop lock and the failure summary. Run by the check's unit tests part.

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { test } from 'node:test';
import { causeLines, hasPass, matches, partKey, snapshot, unclaimedFiles, withLock, writePass } from './lib.mjs';

const tempDir = () => fs.mkdtempSync(path.join(os.tmpdir(), 'check-test-'));

const core = { name: 'core', commands: ['test core'], tools: ['dotnet'], paths: ['src/Core/'] };
const app = { name: 'app', commands: ['test app'], tools: ['dotnet'], paths: ['src/App/'] };
const definition = { parts: [core, app], globalInputs: ['global.json', '**/packages.lock.json', '.gitignore'], affectsNoCheck: ['README.md', 'docs/'] };
const toolVersions = { dotnet: '11.0.100' };

function repo(files) {
    const root = tempDir();
    const git = (...args) => {
        const run = spawnSync('git', args, { cwd: root, encoding: 'utf8' });
        assert.equal(run.status, 0, run.stderr);
        return run.stdout;
    };
    git('init', '-q');
    git('config', 'user.email', 'check@example.invalid');
    git('config', 'user.name', 'check');
    git('config', 'core.autocrlf', 'false');
    write(root, files);
    git('add', '--all');
    git('commit', '-q', '-m', 'start');
    return { root, git };
}

function write(root, files) {
    for (const [file, content] of Object.entries(files)) {
        fs.mkdirSync(path.dirname(path.join(root, file)), { recursive: true });
        fs.writeFileSync(path.join(root, file), content);
    }
}

const start = {
    'src/Core/a.cs': 'a', 'src/App/b.cs': 'b', 'global.json': '{}', 'src/App/packages.lock.json': '{}',
    'README.md': 'hi', 'docs/x.md': 'x', '.gitignore': 'bin/\n',
};

function keys(root) {
    const tree = snapshot(root);
    const unclaimed = unclaimedFiles(tree.entries.map(e => e.file), definition);
    const options = { globalInputs: definition.globalInputs, toolVersions, unclaimed };
    return { core: partKey(core, tree, options), app: partKey(app, tree, options), unclaimed };
}

test('patterns: a directory, a name anywhere, an exact file', () => {
    assert.ok(matches('src/Core/a.cs', 'src/Core/'));
    assert.ok(!matches('src/CoreX/a.cs', 'src/Core/'));
    assert.ok(matches('src/App/packages.lock.json', '**/packages.lock.json'));
    assert.ok(matches('packages.lock.json', '**/packages.lock.json'));
    assert.ok(!matches('x-packages.lock.json', '**/packages.lock.json'));
    assert.ok(matches('global.json', 'global.json'));
    assert.ok(!matches('src/global.json', 'global.json'));
});

test('a file no part, global input or no-check entry names is unclaimed', () => {
    const files = ['src/Core/a.cs', 'global.json', 'README.md', 'docs/x.md', 'tools/new.ps1'];
    assert.deepEqual(unclaimedFiles(files, definition), ['tools/new.ps1']);
});

test('changing a file one part reads changes that part key only', () => {
    const { root } = repo(start);
    const before = keys(root);
    assert.deepEqual(before.unclaimed, []);
    write(root, { 'src/Core/a.cs': 'a2' });
    const after = keys(root);
    assert.notEqual(after.core, before.core);
    assert.equal(after.app, before.app);
});

test('a dirty tree counts: modified, new and deleted files, without touching the real index', () => {
    const { root, git } = repo(start);
    const clean = keys(root);

    write(root, { 'src/App/new.cs': 'n' });
    const added = keys(root);
    assert.notEqual(added.app, clean.app);
    assert.equal(added.core, clean.core);
    assert.equal(git('status', '--porcelain'), '?? src/App/new.cs\n');

    fs.rmSync(path.join(root, 'src/App/new.cs'));
    assert.equal(keys(root).app, clean.app);

    fs.rmSync(path.join(root, 'src/App/b.cs'));
    assert.notEqual(keys(root).app, clean.app);
    assert.equal(git('status', '--porcelain'), ' D src/App/b.cs\n');
});

test('an ignored file counts for nothing', () => {
    const { root } = repo(start);
    const before = keys(root);
    write(root, { 'bin/out.dll': 'x', 'src/Core/bin/out.dll': 'y' });
    assert.deepEqual(keys(root), before);
});

test('a global input changes every key', () => {
    const { root } = repo(start);
    const before = keys(root);
    write(root, { 'global.json': '{"sdk":{}}' });
    const after = keys(root);
    assert.notEqual(after.core, before.core);
    assert.notEqual(after.app, before.app);
});

test('an unclaimed file changes every key, a no-check file none', () => {
    const { root } = repo(start);
    const before = keys(root);
    write(root, { 'README.md': 'changed', 'docs/y.md': 'new' });
    assert.deepEqual(keys(root), before);
    write(root, { 'tools/new.ps1': 'x' });
    const after = keys(root);
    assert.notEqual(after.core, before.core);
    assert.notEqual(after.app, before.app);
});

test('commands and tool versions are in the key', () => {
    const { root } = repo(start);
    const tree = snapshot(root);
    const options = { globalInputs: [], toolVersions, unclaimed: [] };
    const key = partKey(core, tree, options);
    assert.notEqual(partKey({ ...core, commands: ['test core --more'] }, tree, options), key);
    assert.notEqual(partKey(core, tree, { ...options, toolVersions: { dotnet: '11.0.101' } }), key);
});

test('a pass is filed under its key, leaving no temp file', () => {
    const passes = path.join(tempDir(), 'passes');
    assert.ok(!hasPass(passes, 'abc'));
    writePass(passes, 'abc', 'ok');
    writePass(passes, 'abc', 'again');
    assert.ok(hasPass(passes, 'abc'));
    assert.deepEqual(fs.readdirSync(passes), ['abc']);
});

test('the lock waits for its holder, is let go after a failure, and is taken from a dead holder', async () => {
    const lock = path.join(tempDir(), 'locks', 'desktop');
    const order = [];
    let waits = 0;
    let release;
    const first = withLock(lock, () => new Promise(resolve => {
        order.push('first');
        release = resolve;
    }));
    const second = withLock(lock, () => order.push('second'), { onWait: () => waits++, pollMs: 10 });
    await new Promise(resolve => setTimeout(resolve, 50));
    assert.deepEqual(order, ['first']);
    release();
    await Promise.all([first, second]);
    assert.deepEqual(order, ['first', 'second']);
    assert.equal(waits, 1);

    await assert.rejects(withLock(lock, () => { throw new Error('boom'); }), /boom/);
    assert.ok(!fs.existsSync(lock));

    fs.mkdirSync(lock, { recursive: true });
    const dead = spawnSync(process.execPath, ['-e', 'process.stdout.write(String(process.pid))'], { encoding: 'utf8' }).stdout;
    fs.writeFileSync(path.join(lock, 'pid'), dead);
    assert.equal(await withLock(lock, () => 'taken', { pollMs: 10 }), 'taken');
});

test('the failure summary keeps the causes, or the last lines', () => {
    const output = ['Restoring', 'a.cs(3,1): error CS1002: ; expected', 'noise', 'Build FAILED.', 'a.cs(3,1): error CS1002: ; expected'].join('\n');
    assert.deepEqual(causeLines(output, 10), ['a.cs(3,1): error CS1002: ; expected', 'Build FAILED.']);
    assert.deepEqual(causeLines('one\ntwo\nthree', 2), ['two', 'three']);
    const strict = ['x.cs(1,1): warning CA1806: does not use the error code', '    0 Error(s)', 'strict: failed.'].join('\n');
    assert.deepEqual(causeLines(strict, 10), ['strict: failed.']);
    const many = Array.from({ length: 50 }, (_, i) => `error ${i}`).join('\n');
    const kept = causeLines(many, 40);
    assert.equal(kept.length, 40);
    assert.match(kept[39], /and 11 more/);
});
