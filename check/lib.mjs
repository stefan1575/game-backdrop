// The one check's machinery (check.mjs has the definition): which files each part reads, the
// key a part's pass is filed under, passes, the desktop lock, and the failure summary.
// Tested by check/lib.test.mjs, which the unit tests part runs.

import { spawnSync } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

/**
 * Whether a repo path (forward slashes) matches a pattern: `dir/` takes everything under it,
 * `** /name` (no space) a file of that name anywhere, anything else that exact file.
 */
export function matches(file, pattern) {
    if (pattern.startsWith('**/')) {
        const name = pattern.slice(3);
        return file === name || file.endsWith(`/${name}`);
    }
    if (pattern.endsWith('/')) return file.startsWith(pattern);
    return file === pattern;
}

const matchesAny = (file, patterns) => patterns.some(p => matches(file, p));

/** The files that no part, global input or "affects no check" entry names. */
export function unclaimedFiles(files, { parts, globalInputs, affectsNoCheck }) {
    const known = [...parts.flatMap(p => p.paths), ...globalInputs, ...affectsNoCheck];
    return files.filter(f => !matchesAny(f, known));
}

function git(root, args, env = {}) {
    const run = spawnSync('git', args, { cwd: root, env: { ...process.env, ...env }, encoding: 'utf8', maxBuffer: 1 << 28 });
    if (run.status !== 0) throw new Error(`git ${args.join(' ')} failed: ${run.stderr || run.error}`);
    return run.stdout;
}

/**
 * The working tree as git sees it, dirty or not: every file that is tracked or untracked but not
 * ignored, with git's object ID for its content as it is on disk, and the whole tree's ID. Made
 * through a temporary index (GIT_INDEX_FILE), so the real index is never touched.
 */
export function snapshot(root) {
    const realIndex = path.resolve(root, git(root, ['rev-parse', '--git-path', 'index']).trim());
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'check-index-'));
    const index = path.join(dir, 'index');
    try {
        if (fs.existsSync(realIndex)) fs.copyFileSync(realIndex, index);
        const env = { GIT_INDEX_FILE: index };
        git(root, ['add', '--all', '--', '.'], env);
        const entries = git(root, ['ls-files', '--stage', '-z'], env).split('\0').filter(Boolean).map(line => {
            const [meta, file] = line.split('\t');
            const [mode, oid] = meta.split(' ');
            return { mode, oid, file };
        });
        return { entries, tree: git(root, ['write-tree'], env).trim() };
    } finally {
        fs.rmSync(dir, { recursive: true, force: true });
    }
}

/**
 * A part's key: its name and commands, its tools' versions, the object IDs of the files it
 * reads and of the global inputs, and the whole tree when some file is unclaimed.
 */
export function partKey(part, { entries, tree }, { globalInputs, toolVersions, unclaimed }) {
    const hash = createHash('sha256');
    const line = text => hash.update(`${text}\n`);
    line('one-check key v1');
    line(`name ${part.name}`);
    for (const command of part.commands) line(`command ${command}`);
    for (const tool of [...part.tools].sort()) line(`tool ${tool} ${toolVersions[tool]}`);
    for (const e of entries) {
        if (matchesAny(e.file, part.paths)) line(`path ${e.mode} ${e.oid} ${e.file}`);
        if (matchesAny(e.file, globalInputs)) line(`global ${e.mode} ${e.oid} ${e.file}`);
    }
    if (unclaimed.length > 0) line(`tree ${tree}`);
    return hash.digest('hex');
}

export const hasPass = (passes, key) => fs.existsSync(path.join(passes, key));

/** Files a pass under its key, atomically: a temp file of its own, then a rename. */
export function writePass(passes, key, content) {
    fs.mkdirSync(passes, { recursive: true });
    const temp = path.join(passes, `.${key}.${process.pid}.${randomBytes(4).toString('hex')}.tmp`);
    fs.writeFileSync(temp, content);
    fs.renameSync(temp, path.join(passes, key));
}

const alive = pid => {
    try {
        process.kill(pid, 0);
        return true;
    } catch (error) {
        return error.code === 'EPERM';
    }
};

/**
 * Runs `work` holding a lock that other checkouts' checks share: a directory made atomically,
 * with the holder's PID in it, taken over when that process is gone. The desktop tests take it,
 * since there is one desktop and one set of global hotkeys for every checkout.
 */
export async function withLock(lockDir, work, { onWait = () => {}, pollMs = 500 } = {}) {
    fs.mkdirSync(path.dirname(lockDir), { recursive: true });
    const owner = path.join(lockDir, 'pid');
    let waited = false;
    for (;;) {
        try {
            fs.mkdirSync(lockDir);
            fs.writeFileSync(owner, String(process.pid));
            break;
        } catch (error) {
            if (error.code !== 'EEXIST') throw error;
        }
        const holder = Number.parseInt(fs.existsSync(owner) ? fs.readFileSync(owner, 'utf8') : '', 10);
        if (Number.isInteger(holder) && !alive(holder)) {
            // Its holder died: move it aside (only one taker wins the rename), then retry.
            try {
                fs.renameSync(lockDir, `${lockDir}.stale.${process.pid}`);
                fs.rmSync(`${lockDir}.stale.${process.pid}`, { recursive: true, force: true });
            } catch {
                // Another checkout took it over first.
            }
            continue;
        }
        if (!waited) {
            onWait(holder);
            waited = true;
        }
        await new Promise(resolve => setTimeout(resolve, pollMs));
    }
    try {
        return await work();
    } finally {
        fs.rmSync(lockDir, { recursive: true, force: true });
    }
}

// A build's warnings (the baseline gates those) and its "0 Error(s)" are not causes.
const notCause = /: warning [A-Z]+\d+:|^\s*0 (Error|Warning)\(s\)$/i;
const causePattern = /\berror\b|\bfailed\b|\bfailure\b|Error Message|Assert\.|Expected:|Actual:|^\s*strict:|^\s+[\w./-]+:\d+$/i;

/**
 * The lines of a failed command's output that say why, at most `max`: those that look like a
 * cause, once each; or its last lines when none do.
 */
export function causeLines(output, max) {
    const lines = output.split(/\r?\n/).map(l => l.trimEnd()).filter(Boolean);
    const seen = new Set();
    const causes = lines.filter(l => causePattern.test(l) && !notCause.test(l) && !seen.has(l) && seen.add(l));
    if (causes.length === 0) return lines.slice(-max);
    return causes.length <= max ? causes : [...causes.slice(0, max - 1), `... and ${causes.length - max + 1} more, above`];
}
