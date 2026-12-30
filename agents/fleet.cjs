// Fleet adapter for a running ninja-p2p sidecar. One JSON request per input
// line, one JSON reply per output line. It only reads and queues files in the
// sidecar's state folder: no HTTP port, no npm packages, no room password.
//   {"id":1,"action":"roster","self":"my-id"}      or "directory":"C:\\..."
//   {"id":2,"action":"status","self":"my-id"}      (ninja-p2p status summary)
//   {"id":3,"action":"send","self":"my-id","kind":"dm","target":"peer","text":"Hi"}
//   {"id":4,"action":"poll","self":"my-id","consume":true}
//   {"id":5,"action":"watch","self":"my-id"}       then {"action":"unwatch"}
// Also accepts ninja-p2p CLI-aligned aliases: peers, inbox, dm, set-status, respond, wait.
'use strict';
const fs = require('node:fs'), path = require('node:path'), os = require('node:os');
const { randomBytes } = require('node:crypto');

const STALE_MS = 20000, MAX_TEXT = 32000;
const NOTICES = new Set(['peer_discovered','peer_updated','peer_left','leaving']);
const record = value => value !== null && typeof value === 'object' && !Array.isArray(value);
const str = value => typeof value === 'string' ? value : '';
const bounded = (value, max) => typeof value === 'string' && value.length > 0 && value.length <= max && !value.includes('\0');
const pause = ms => Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);

// Windows can deny access for a moment while another process replaces or
// removes the same file or folder.
function retry(action) {
    for (let attempt = 0; ; attempt++) {
        try { return action(); }
        catch (error) {
            if (attempt >= 10 || !['EPERM','EACCES','EBUSY'].includes(error.code)) throw error;
            pause(10);
        }
    }
}

function readJson(file) {
    try { return JSON.parse(retry(() => fs.readFileSync(file, 'utf8'))); }
    catch { return null; }
}

function jsonNames(folder) {
    try { return retry(() => fs.readdirSync(folder)).filter(name => name.endsWith('.json')).sort(); }
    catch (error) { if (error.code === 'ENOENT') return []; throw error; }
}

function resolveDirectory(request) {
    if (request.directory !== undefined) {
        if (typeof request.directory !== 'string' || !path.isAbsolute(request.directory)) throw Error('Use an absolute state folder.');
        return path.resolve(request.directory);
    }
    if (typeof request.self !== 'string' || !/^[A-Za-z0-9_-]{1,128}$/.test(request.self)) throw Error('Invalid ID.');
    return path.join(os.homedir(), '.ninja-p2p', request.self);
}

// Same rules as isValidAgentWorkState in ninja-p2p.
function validWork(work) {
    if (!record(work)) return false;
    const number = value => value == null || typeof value === 'number' && Number.isFinite(value);
    return ['task','repo','branch','head','lane','gpu','hostBusy'].every(key => work[key] == null || typeof work[key] === 'string') &&
        ['owns','dirty'].every(key => work[key] == null || Array.isArray(work[key]) && work[key].every(item => typeof item === 'string')) &&
        number(work.updatedAt) && number(work.ttlSec) && !(work.ttlSec < 0);
}

function expired(work, now) {
    return !!work && work.ttlSec > 0 && typeof work.updatedAt === 'number' && now > work.updatedAt + work.ttlSec * 1000;
}

function normalize(value) {
    let text = value.trim().replace(/\\/g, '/').replace(/\/+/g, '/');
    while (text.startsWith('./')) text = text.slice(2);
    while (text.length > 1 && text.endsWith('/')) text = text.slice(0, -1);
    return text;
}

const overlap = (a, b) => a === b || a.startsWith(b + '/') || b.startsWith(a + '/');

function findConflicts(peers) {
    const paths = list => [...new Set((list ?? []).map(normalize).filter(Boolean))];
    const claims = [...new Map(peers.filter(p => p.work && !p.workExpired && (p.self || p.online)).map(p => [p.streamId, {
        id:p.streamId, repo:p.work.repo?.trim() || null, owns:paths(p.work.owns), dirty:paths(p.work.dirty)
    }])).values()].sort((a, b) => a.id < b.id ? -1 : 1);
    const conflicts = [];
    const compare = (kind, repo, a, left, b, right) => {
        for (const pathA of left) for (const pathB of right)
            if (overlap(pathA, pathB)) conflicts.push({kind, repo, pathA, pathB, peers:[a.id, b.id]});
    };
    claims.forEach((a, i) => claims.slice(i + 1).forEach(b => {
        if (a.repo && b.repo && a.repo !== b.repo) return;
        const repo = a.repo ?? b.repo;
        compare('owns_overlap', repo, a, a.owns, b, b.owns);
        compare('owns_dirty_overlap', repo, a, a.owns, b, b.dirty);
        compare('owns_dirty_overlap', repo, b, b.owns, a, a.dirty);
    }));
    return conflicts;
}

function running(pid) {
    if (!Number.isSafeInteger(pid) || pid <= 0) return false;
    try { process.kill(pid, 0); return true; }
    catch (error) { return error.code === 'EPERM'; }
}

function roster(directory, now = Date.now()) {
    const session = readJson(path.join(directory, 'session.json'));
    const saved = readJson(path.join(directory, 'presence.json'));
    const presence = record(saved) && str(saved.status) ? saved : null;
    const list = readJson(path.join(directory, 'peers.json'));
    const alive = running(session?.pid);
    const stale = !(session?.updatedAt > 0) || now - session.updatedAt > STALE_MS;
    const state = !alive ? 'stopped' : stale ? 'stale' : 'live';
    const work = value => {
        const valid = validWork(value) ? value : null;
        return {work:valid, workExpired:expired(valid, now)};
    };
    const self = {self:true, streamId:str(session?.streamId) || path.basename(directory), name:str(session?.name),
        role:str(session?.role), online:state === 'live', connected:state === 'live' && session.connected === true, state,
        status:presence?.status ?? '', statusDetail:str(presence?.statusDetail), ...work(presence?.work)};
    const peers = (Array.isArray(list) ? list : []).filter(p => record(p) && bounded(p.streamId, 128)).map(p => {
        const online = state === 'live' && p.connected === true;
        return {streamId:p.streamId, name:str(p.name) || p.streamId, role:str(p.role) || 'unknown', online,
            reportedConnected:p.connected === true, status:str(p.status) || (online ? 'online' : 'offline'),
            statusDetail:str(p.statusDetail), runtime:str(p.agentProfile?.runtime), model:str(p.agentProfile?.model),
            lastSeenAt:typeof p.lastSeenAt === 'number' ? p.lastSeenAt : null, ...work(p.work)};
    }).sort((a, b) => b.online - a.online || (a.streamId < b.streamId ? -1 : 1));
    // The room name grants access together with the password. Leave it out.
    return {state, self, onlineCount:peers.filter(p => p.online).length, knownCount:peers.length, peers,
        conflicts:findConflicts([...peers, self])};
}

function status(directory, now = Date.now()) {
    const report = roster(directory, now);
    const session = readJson(path.join(directory, 'session.json'));
    const pending = pendingNames(directory).length;
    const queued = jsonNames(path.join(directory, 'outbox')).length;
    return {
        state:report.state,
        pid:typeof session?.pid === 'number' ? session.pid : null,
        running:report.state !== 'stopped',
        connected:report.self.connected,
        stale:report.state === 'stale',
        streamId:report.self.streamId,
        status:report.self.status,
        statusDetail:report.self.statusDetail,
        work:report.self.work,
        workExpired:report.self.workExpired,
        pending,
        queued,
        peersKnown:report.knownCount,
        peersConnected:report.onlineCount,
        peers:report.peers,
        conflicts:report.conflicts
    };
}

let lastQueued = 0;
function send(directory, request) {
    // A mistyped ID must not create a folder that no sidecar will ever read.
    if (!fs.existsSync(path.join(directory, 'session.json'))) throw Error('Start Ninja first.');
    const {kind, target, text, status:statusState, detail, work, requestId, result, error:responseError} = request;
    const message = value => typeof value === 'string' && value.trim() && !value.includes('\0') &&
        Buffer.byteLength(JSON.stringify(value)) <= MAX_TEXT;
    let action;
    if (kind === 'dm' || kind === 'handoff') {
        const body = kind === 'dm' ? text : request.request ?? text;
        if (!bounded(target, 128) || !message(body)) throw Error('Check the peer and message.');
        action = kind === 'dm' ? {kind, target, text:body} : {kind, target, request:body};
    } else if (kind === 'chat') {
        if (!message(text)) throw Error('Check the message.');
        action = {kind, text};
    } else if (kind === 'response') {
        if (!bounded(target, 128) || !bounded(requestId, 128) ||
            (responseError != null && (typeof responseError !== 'string' || responseError.includes('\0'))))
            throw Error('Check the peer and request ID.');
        action = {kind, target, requestId};
        if (responseError != null) action.error = responseError;
        else if (result !== undefined) action.result = result;
    } else if (kind === 'status') {
        if (!bounded(statusState, 128) || detail != null && typeof detail !== 'string' || work != null && !validWork(work))
            throw Error('Check the status.');
        action = {kind, status:statusState, detail:detail ?? ''};
        // Omitted work keeps the current claim. An explicit null clears it.
        if (work !== undefined) action.work = work && {...work, updatedAt:work.updatedAt ?? Date.now()};
    } else throw Error('Unknown message kind.');
    lastQueued = Math.max(Date.now(), lastQueued + 1);
    const queued = {...action, id:randomBytes(12).toString('base64url'), createdAt:lastQueued};
    const outbox = path.join(directory, 'outbox');
    fs.mkdirSync(outbox, {recursive:true});
    const file = path.join(outbox, `${queued.createdAt}_${queued.id}.json`), temp = `${file}.tmp`;
    try {
        fs.writeFileSync(temp, JSON.stringify(queued, null, 2) + '\n');
        retry(() => fs.renameSync(temp, file));
    } finally { fs.rmSync(temp, {force:true}); }
    return {id:queued.id, createdAt:queued.createdAt, kind, queued:true, state:roster(directory).state};
}

function validEnvelope(e) {
    return record(e) && e.v === 1 && bounded(e.id, 128) && bounded(e.type, 64) && record(e.from) &&
        bounded(e.from.streamId, 128) && bounded(e.from.role, 64) && bounded(e.from.name, 256) &&
        bounded(e.from.instanceId, 128) && Number.isFinite(e.ts) &&
        (e.to == null || bounded(e.to, 128)) && (e.topic == null || bounded(e.topic, 256));
}

const isNotice = e => e.type === 'event' && NOTICES.has(e.payload?.kind);

function load(folder, name) {
    const file = path.join(folder, name), item = readJson(file);
    return validEnvelope(item?.envelope) ? {envelope:item.envelope, receivedAt:item.receivedAt, file} : null;
}

// Handoffs stay in their own folder as Ninja's record of what was delivered.
// An empty .read folder marks one as consumed.
function pendingNames(directory) {
    const handoffs = path.join(directory, 'handoffs');
    return [...jsonNames(path.join(directory, 'inbox')).map(name => ['inbox', name]),
        ...jsonNames(handoffs).filter(name => !fs.existsSync(path.join(handoffs, name + '.read'))).map(name => ['handoffs', name])];
}

function claim(directory, item) {
    const folder = path.dirname(item.file);
    try {
        if (path.basename(folder) === 'handoffs') fs.mkdirSync(item.file + '.read');
        else {
            // Two simultaneous renames of one file can both succeed on Windows,
            // but only one reader can create this folder.
            const archive = path.join(directory, 'archive'), target = path.join(archive, path.basename(item.file));
            const lock = target + '.claim';
            fs.mkdirSync(archive, {recursive:true});
            // A reader that crashed here must not hide the message for good.
            retry(() => {
                if (Date.now() - (fs.statSync(lock, {throwIfNoEntry:false})?.mtimeMs ?? Infinity) > 30000) fs.rmdirSync(lock);
                fs.mkdirSync(lock);
            });
            try { retry(() => fs.renameSync(item.file, target)); } finally { retry(() => fs.rmdirSync(lock)); }
        }
        return true;
    } catch (error) {
        // Another reader has already taken this message.
        if (error.code === 'EEXIST' || error.code === 'ENOENT') return false;
        throw error;
    }
}

function poll(directory, {consume = false, includeNotices = false, take = 100} = {}) {
    if (!Number.isSafeInteger(take) || take < 0) throw Error('Invalid count.');
    const items = pendingNames(directory).map(([folder, name]) => load(path.join(directory, folder), name))
        .filter(item => item && (includeNotices || !isNotice(item.envelope)))
        .sort((a, b) => a.envelope.ts - b.envelope.ts);
    const messages = [];
    for (const item of items) {
        if (messages.length >= take) break;
        if (consume && !claim(directory, item)) continue;
        messages.push({...item.envelope, receivedAt:item.receivedAt});
    }
    return {messages};
}

// Report each new message once and leave it in the inbox. The timer covers
// missed notifications and a handoff folder that Ninja creates later.
function watch(directory, {includeNotices = false} = {}, report) {
    const seen = new Set(pendingNames(directory).map(([, name]) => name)), watchers = new Map();
    let queued;
    const show = (folder, name) => {
        if (seen.has(name)) return;
        // A second reader may archive the message before this one opens it.
        const item = load(path.join(directory, folder), name) ??
            (folder === 'inbox' ? load(path.join(directory, 'archive'), name) : null);
        if (!item) return;
        seen.add(name);
        if (includeNotices || !isNotice(item.envelope)) report({...item.envelope, receivedAt:item.receivedAt});
    };
    const scan = () => { queued = undefined; for (const [folder, name] of pendingNames(directory)) show(folder, name); };
    const attach = () => {
        for (const folder of ['inbox','handoffs']) {
            if (watchers.has(folder)) continue;
            try {
                const watcher = fs.watch(path.join(directory, folder), (_, name) => {
                    if (name?.endsWith('.json') && folder === 'inbox') show(folder, name);
                    queued ??= setTimeout(scan, 10);
                });
                watcher.on('error', () => { watcher.close(); watchers.delete(folder); });
                watchers.set(folder, watcher);
            } catch (error) { if (error.code !== 'ENOENT') throw error; }
        }
        scan();
    };
    attach();
    const timer = setInterval(attach, 2000);
    return () => { clearInterval(timer); clearTimeout(queued); for (const watcher of watchers.values()) watcher.close(); };
}

function main(input = process.stdin, output = process.stdout) {
    const write = value => output.write(JSON.stringify(value) + '\n');
    let unwatch;
    const stop = () => { unwatch?.(); unwatch = undefined; };
    const lines = require('node:readline').createInterface({input, terminal:false});
    lines.on('close', stop);
    lines.on('line', line => {
        if (!line.trim()) return;
        let id = null;
        try {
            const request = JSON.parse(line);
            if (!record(request)) throw Error('Expected an object.');
            id = request.id ?? null;
            if (request.action === 'unwatch') { stop(); return write({id, ok:true, result:{watching:false}}); }
            const directory = resolveDirectory(request);
            let result;
            if (request.action === 'roster' || request.action === 'peers') result = roster(directory);
            else if (request.action === 'status') result = status(directory);
            else if (request.action === 'send') result = send(directory, request);
            else if (request.action === 'dm') result = send(directory, {...request, kind:'dm'});
            else if (request.action === 'set-status') result = send(directory, {...request, kind:'status', status:request.status ?? request.state});
            else if (request.action === 'respond') result = send(directory, {...request, kind:'response'});
            else if (request.action === 'poll' || request.action === 'inbox')
                result = poll(directory, {...request, consume:request.consume === true || request.peek === false});
            else if (request.action === 'wait') {
                const existing = poll(directory, {consume:false, includeNotices:request.includeNotices === true, take:request.take ?? 100});
                if (existing.messages.length > 0) result = {timedOut:false, messages:existing.messages};
                else {
                    const timeoutMs = Number.isSafeInteger(request.timeoutMs) && request.timeoutMs >= 0 ? request.timeoutMs : 5000;
                    let settled = false;
                    let timer;
                    let stopWait;
                    const finish = payload => {
                        if (settled) return;
                        settled = true;
                        clearTimeout(timer);
                        stopWait?.();
                        write({id, ok:true, result:payload});
                    };
                    stopWait = watch(directory, request, message => finish({timedOut:false, messages:[message]}));
                    timer = setTimeout(() => finish({timedOut:true, messages:[]}), timeoutMs);
                    return;
                }
            } else if (request.action === 'watch') {
                stop();
                unwatch = watch(directory, request, message => write({id, event:'message', message}));
                result = {watching:true};
            } else throw Error('Unknown action.');
            write({id, ok:true, result});
        } catch (error) { write({id, ok:false, error:error.message}); }
    });
}

module.exports = {roster, status, send, poll, watch, findConflicts, main};
if (require.main === module) main();
