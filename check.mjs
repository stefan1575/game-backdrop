// The one check: `node check.mjs` from the repo root. Installs (a locked NuGet restore), then
// runs its parts in order, stopping at the first failure. A part whose key has a pass in
// ~/.cache/game-backdrop/passes/ is skipped; passes are written only with ORCHESTRATOR_TRUSTED=1,
// and CHECK_FULL=1 reuses none. The machinery is in check/lib.mjs.

import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { causeLines, hasPass, partKey, snapshot, unclaimedFiles, withLock, writePass } from './check/lib.mjs';

const root = path.dirname(fileURLToPath(import.meta.url));
const cache = path.join(os.homedir(), '.cache', 'game-backdrop');
const passes = path.join(cache, 'passes');

const solution = ['src/', 'tests/', 'tools/TestWindow/', 'strict/Scan/'];

// The parts, in order. `paths` are what a part reads (a `dir/` takes all under it); for .NET the
// analyzers and the import boundaries run inside the compiler, so the first part is all three.
const parts = [
    {
        name: 'types+lint+boundaries',
        commands: ['pwsh -NoProfile -File strict/check.ps1'],
        tools: ['dotnet', 'pwsh'],
        paths: [...solution, 'strict/'],
    },
    {
        name: 'build',
        commands: [
            'dotnet build GameBackdrop.slnx -c Release --no-restore -nologo',
            'dotnet publish src/GameBackdrop -c Release --no-restore -nologo',
        ],
        tools: ['dotnet'],
        paths: solution,
    },
    {
        name: 'unit tests',
        commands: [
            'node --test check/lib.test.mjs',
            'dotnet test tests/GameBackdrop.Core.Tests -c Release --no-restore -nologo',
        ],
        tools: ['dotnet', 'node'],
        paths: ['src/GameBackdrop.Core/', 'tests/GameBackdrop.Core.Tests/'],
    },
    {
        // The Win32 port against real TestWindow windows: this repo's browser tests.
        name: 'desktop tests',
        commands: [
            'dotnet build tools/TestWindow -c Release --no-restore -nologo',
            'dotnet test tests/GameBackdrop.Windows.Tests -c Release --no-restore -nologo',
        ],
        tools: ['dotnet'],
        paths: ['src/GameBackdrop.Core/', 'src/GameBackdrop.Windows/', 'tools/TestWindow/', 'tests/GameBackdrop.Windows.Tests/'],
        desktop: true,
    },
];

// In every key: the toolchain pin, the lockfiles, the shared build config, and this check.
const globalInputs = [
    'global.json', '**/packages.lock.json', 'Directory.Build.props', 'Directory.Build.targets',
    '.editorconfig', 'GameBackdrop.slnx', '.gitignore', 'check.mjs', 'check/',
];

// Read by no part. Any other file no part claims puts the whole tree in every key.
const affectsNoCheck = [
    'AGENTS.md', 'CLAUDE.md', 'README.md', 'LICENSE', 'docs/', 'bucket/', '.github/',
    'tools/make-icon.ps1', 'tools/update-scoop-manifest.ps1',
    // Run by hand (the safe run takes over the screen; proof pushes): no part could run them.
    'tools/safe-run.ps1', 'tools/proof.ps1',
    // Read by the orchestrator, not by the check: no part's result depends on it.
    '.orchestrator.json',
];

const install = 'dotnet restore GameBackdrop.slnx --locked-mode -nologo';

const say = text => process.stdout.write(`check: ${text}\n`);

// A failure, thrown so the desktop lock is let go on the way out, and summarized last.
class Failure extends Error {
    constructor(what, command, output) {
        super(what);
        this.command = command;
        this.output = output;
    }
}

function fail(what, command, output) {
    throw new Failure(what, command, output);
}

function report(failure) {
    process.stdout.write('\n==================== check failed ====================\n');
    say(`FAILED: ${failure.message}`);
    if (failure.command) say(`command: ${failure.command}`);
    for (const line of causeLines(failure.output, 40)) process.stdout.write(`  ${line}\n`);
    say(`FAILED: ${failure.message}`);
}

const versionOf = (exe, args = ['--version']) => {
    const run = spawnSync(exe, args, { cwd: root, encoding: 'utf8' });
    return run.status === 0 ? run.stdout.trim() : null;
};

// The pinned SDK (global.json): the first dotnet that resolves it from the repo root. A dotnet
// with no SDKs can come first on PATH (this PC); Scoop's then.
function findDotnet() {
    const exe = process.platform === 'win32' ? 'dotnet.exe' : 'dotnet';
    const dirs = [
        ...(process.env.PATH ?? '').split(path.delimiter),
        process.env.DOTNET_ROOT,
        path.join(os.homedir(), 'scoop', 'apps', 'dotnet-sdk', 'current'),
        path.join(os.homedir(), '.dotnet'),
    ].filter(Boolean);
    for (const dir of dirs) {
        const candidate = path.join(dir, exe);
        if (!fs.existsSync(candidate)) continue;
        const version = versionOf(candidate);
        if (version) return { dir, version };
    }
    return null;
}

// Runs a command, its output both shown and kept for the failure summary.
function run(command, env) {
    const [name, ...args] = command.split(' ');
    const exe = name === 'node' ? process.execPath : name;
    return new Promise(resolve => {
        const child = spawn(exe, args, { cwd: root, env, stdio: ['ignore', 'pipe', 'pipe'] });
        let output = '';
        const keep = chunk => {
            process.stdout.write(chunk);
            output += chunk;
        };
        child.stdout.on('data', keep);
        child.stderr.on('data', keep);
        child.on('error', error => resolve({ code: -1, output: `${output}\nerror: ${error.message}` }));
        child.on('close', code => resolve({ code, output }));
    });
}

async function main() {
    const full = process.env.CHECK_FULL === '1';
    const trusted = process.env.ORCHESTRATOR_TRUSTED === '1';

    const dotnet = findDotnet();
    if (!dotnet) fail('no .NET SDK matches global.json (install it, e.g. `scoop install dotnet-sdk`)', null, '');
    const toolVersions = {
        dotnet: dotnet.version,
        node: process.version,
        pwsh: versionOf('pwsh', ['-NoProfile', '-Command', '$PSVersionTable.PSVersion.ToString()']),
    };
    if (!toolVersions.pwsh) fail('pwsh (PowerShell 7) is not on PATH', null, '');
    say(`dotnet ${toolVersions.dotnet} (${dotnet.dir}), node ${toolVersions.node}, pwsh ${toolVersions.pwsh}`);

    // No prompts, no build servers shared with another checkout, no restore that rewrites a lockfile.
    const env = {
        ...process.env,
        PATH: `${dotnet.dir}${path.delimiter}${process.env.PATH ?? ''}`,
        DOTNET_NOLOGO: '1',
        DOTNET_CLI_TELEMETRY_OPTOUT: '1',
        DOTNET_SKIP_FIRST_TIME_EXPERIENCE: '1',
        MSBUILDDISABLENODEREUSE: '1',
        RestoreLockedMode: 'true',
    };

    say(`install: ${install}`);
    const restored = await run(install, env);
    if (restored.code !== 0) fail('install', install, restored.output);

    const tree = snapshot(root);
    const unclaimed = unclaimedFiles(tree.entries.map(e => e.file), { parts, globalInputs, affectsNoCheck });
    if (unclaimed.length > 0) {
        say(`${unclaimed.length} file(s) no part claims, so the whole tree is in every key: ${unclaimed.slice(0, 5).join(', ')}${unclaimed.length > 5 ? ', ...' : ''}`);
    }
    if (full) say('CHECK_FULL=1: reusing no pass');
    if (!trusted) say('ORCHESTRATOR_TRUSTED is not 1: writing no pass');

    for (const part of parts) {
        const key = partKey(part, tree, { globalInputs, toolVersions, unclaimed });
        if (!full && hasPass(passes, key)) {
            say(`skip ${part.name}: passed before (${key.slice(0, 12)})`);
            continue;
        }
        const runPart = async () => {
            for (const command of part.commands) {
                say(`${part.name}: ${command}`);
                const result = await run(command, env);
                if (result.code !== 0) fail(`${part.name} (exit ${result.code})`, command, result.output);
            }
        };
        if (part.desktop) {
            await withLock(path.join(cache, 'locks', 'desktop'), runPart, {
                onWait: pid => say(`${part.name}: waiting for another checkout's desktop tests (pid ${pid})`),
            });
        } else {
            await runPart();
        }
        if (trusted) writePass(passes, key, `${JSON.stringify({ part: part.name, at: new Date().toISOString(), root })}\n`);
        say(`passed ${part.name}`);
    }
    say('passed');
}

try {
    await main();
} catch (error) {
    if (!(error instanceof Failure)) throw error;
    report(error);
    process.exitCode = 1;
}
