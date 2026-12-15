// Arcane Work v1. One explicit interaction per invocation. The host owns durable
// storage. No input is a program, path, URL, model parameter or tool invocation.
'use strict';
const crypto = require('node:crypto');
const prefix = 'Arcane Work v1 ';
const minute = 60000, day = 1440 * minute;
const invitation = 10 * minute, lifetime = 30 * day;
const fresh = () => crypto.randomBytes(16).toString('hex');
const hash = text => crypto.createHash('sha256').update(text).digest('hex');
const encode = value => Buffer.from(value).toString('base64url');
const decode = value => Buffer.from(value, 'base64url');
const id = value => typeof value === 'string' && /^[0-9a-f]{32}$/.test(value);
const route = value => typeof value === 'string' && /^[a-zA-Z0-9_-]{1,128}$/.test(value);
const modelId = value => typeof value === 'string' && /^[a-zA-Z0-9][a-zA-Z0-9._+:/-]{0,127}$/.test(value);
const text = value => typeof value === 'string' && value.trim() && !value.includes('\0') &&
    value.length <= 2000 && Buffer.byteLength(JSON.stringify(value)) <= 8000;
const done = status => ['finished', 'failed', 'stopped'].includes(status);
const key = value => typeof value === 'string' && /^[a-zA-Z0-9_-]{43}$/.test(value) && encode(decode(value)) === value;
const newKey = () => crypto.generateKeyPairSync('x25519').privateKey.export({ format: 'jwk' });
const requireValid = test => { if (!test) throw new Error('Invalid work record'); };

// Each pairing uses a fresh local key, bound to the account, profile and room
// by the journal. Compare the transcript on a separate trusted channel.
function derive(pair, room, purpose) {
    const shared = crypto.diffieHellman({
        privateKey: crypto.createPrivateKey({ key: pair.local, format: 'jwk' }),
        publicKey: crypto.createPublicKey({ key: { kty: 'OKP', crv: 'X25519', x: pair.other }, format: 'jwk' })
    });
    const transcript = [prefix, room, pair.id, pair.created, pair.a, pair.b,
        pair.model ? ['generate-text', pair.model, 256] : 'review-text',
        pair.incoming ? pair.other : pair.local.x, pair.incoming ? pair.local.x : pair.other];
    return Buffer.from(crypto.hkdfSync('sha256', shared, Buffer.from(hash(JSON.stringify(transcript)), 'hex'), purpose, 32));
}

function code(pair, room) {
    return derive(pair, room, 'compare').toString('hex').slice(0, 16).toUpperCase().match(/.{4}/g).join(' ');
}

function seal(pair, room, from, packet, content) {
    const iv = crypto.randomBytes(12);
    const cipher = crypto.createCipheriv('aes-256-gcm', derive(pair, room, 'from/' + from), iv);
    cipher.setAAD(Buffer.from(packet));
    const body = Buffer.concat([cipher.update(JSON.stringify(content)), cipher.final()]);
    return encode(Buffer.concat([iv, body, cipher.getAuthTag()]));
}

function open(pair, room, from, packet, content) {
    const data = decode(content);
    const cipher = crypto.createDecipheriv('aes-256-gcm', derive(pair, room, 'from/' + from), data.subarray(0, 12));
    cipher.setAAD(Buffer.from(packet));
    cipher.setAuthTag(data.subarray(-16));
    return JSON.parse(Buffer.concat([cipher.update(data.subarray(12, -16)), cipher.final()]).toString('utf8'));
}

function specification(pair, from, to, prompt, created, job = fresh(), project = fresh()) {
    return { version: 1, operation: pair.model ? 'generate-text' : 'review-text', pair: pair.id, from, to, job, project, parent: null,
        created, deadline: Math.min(created + day, pair.created + lifetime), maxReplies: 1,
        maxCharacters: 2000, prompt, inputHash: hash(prompt) };
}

class Work {
    constructor(state, self, room, now = Date.now()) {
        this.self = self;
        this.room = room;
        this.now = now;
        this.db = state || { version: 1, self, room, pairs: [], jobs: [], pending: [], sent: [], seen: {}, retired: {} };
        requireValid(route(self) && this.db.version === 1 && this.db.self === self && this.db.room === room);
        this.warning = '';
    }

    ready(p) { return p.mine && p.theirs && this.now < p.created + lifetime; }
    peer(p) { return p.incoming ? p.a : p.b; }
    pair(pairId) { return this.db.pairs.find(p => p.id === pairId); }

    queue(p, body, plain = false) {
        const packet = fresh();
        const data = plain ? body : seal(p, this.room, this.self, packet, { ...body, permit: p.theirs });
        const request = prefix + JSON.stringify({ pair: p.id, packet, data });
        requireValid(request.length <= 16000);
        // While the local queue is unavailable, a newer state snapshot or
        // stop request supersedes an unsent update for this same job.
        if (body.job) this.db.pending = this.db.pending.filter(m => m.pair !== p.id || m.job !== body.job);
        this.db.pending.push({ packet, pair: p.id, job: body.job, peer: this.peer(p), request });
    }

    revoke(p, notify) {
        this.db.pending = this.db.pending.filter(m => m.pair !== p.id);
        if (notify && this.ready(p)) this.queue(p, { type: 'revoke' });
        this.db.pairs = this.db.pairs.filter(item => item !== p);
        this.db.retired[p.id] = p.created + lifetime;
        // A remote revocation cannot erase a person's saved result.
        for (const j of this.db.jobs.filter(j => j.spec.pair === p.id)) {
            j.disconnected = true;
            if (!done(j.status)) { j.status = 'disconnected'; j.stopping = false; }
        }
    }

    expire() {
        for (const p of [...this.db.pairs]) {
            if (this.now >= p.created + (p.mine && p.theirs ? lifetime : invitation)) this.revoke(p, false);
        }
        this.db.jobs = this.db.jobs.filter(j => this.now < j.spec.deadline + 7 * day);
        for (const j of this.db.jobs) {
            if (!j.disconnected && j.incoming && !done(j.status) && this.now >= j.spec.deadline)
                this.advance(j, 'stopped');
        }
        for (const table of [this.db.seen, this.db.retired])
            for (const [entry, until] of Object.entries(table)) if (this.now >= until) delete table[entry];
    }

    // Ninja may redeliver a packet, or deliver a later revision first.
    // Only authenticated messages from the expected route can change a job.
    receive(envelope) {
        const from = envelope?.from?.streamId, request = envelope?.payload?.request;
        if (envelope?.type !== 'handoff' || envelope.to !== this.self || from === this.self || !route(from) ||
            typeof request !== 'string' || !request.startsWith(prefix) || request.length > 16000) return;
        const stamp = hash(from + '\0' + request);
        if (this.db.seen[stamp]) return;
        try {
            const { pair, packet, data } = JSON.parse(request.slice(prefix.length));
            requireValid(id(pair) && id(packet));
            if (this.db.retired[pair]) return;
            let p = this.pair(pair);
            if (!p && data?.type === 'invite') {
                if (!Number.isSafeInteger(data.created) || this.now >= data.created + invitation) return;
                requireValid(data.operation === 'review-text' && key(data.publicKey) && Number.isSafeInteger(data.created) &&
                    data.created <= this.now + minute && this.now < data.created + invitation &&
                    this.db.pairs.length < 24 && !this.db.pairs.some(item => this.peer(item) === from));
                p = { id: pair, created: data.created, incoming: true, a: from, b: this.self, other: data.publicKey };
                this.db.pairs.push(p);
            } else {
                if (!p || this.peer(p) !== from || !p.local) return;
                if (data?.type === 'answer' && !p.incoming && !p.other && key(data.publicKey)) {
                    const other = data.publicKey;
                    if (data.model !== undefined) requireValid(modelId(data.model));
                    code({ ...p, other, model: data.model }, this.room); // reject invalid public keys before pinning
                    p.other = other;
                    if (data.model) p.model = data.model;
                } else {
                    if (!p.other || typeof data !== 'string') return;
                    const body = open(p, this.room, from, packet, data);
                    if (body.type === 'confirm') {
                        requireValid(id(body.proof) && (!p.theirs || p.theirs === body.proof));
                        p.theirs = body.proof;
                    } else {
                        if (!this.ready(p) || body.permit !== p.mine) return;
                        if (body.type === 'revoke') this.revoke(p, false);
                        else this.apply(p, body);
                    }
                }
            }
            this.db.seen[stamp] = p.created + lifetime;
        } catch {
            this.warning = 'Ignored an invalid or conflicting request.';
        }
    }

    advance(j, status, result = '') {
        j.seq++;
        j.status = status;
        j.result = result;
        j.events.push({ seq: j.seq, status, result, resultHash: hash(result) });
        j.events = j.events.slice(-3);
        this.snapshot(j, j.seq - 1);
    }

    snapshot(j, after) {
        const { job, project, pair } = j.spec;
        const events = j.events.filter(e => e.seq > after);
        this.queue(this.pair(pair), { type: 'state', job, project, digest: j.digest,
            events: events.length ? events : j.events.slice(-1) });
    }

    request(j) {
        this.queue(this.pair(j.spec.pair), { type: j.stopping ? 'stop' : 'sync', job: j.spec.job,
            project: j.spec.project, digest: j.digest, after: j.seq, spec: j.spec });
        j.checked = this.now;
    }

    apply(p, body) {
        const { job, digest, project, type } = body;
        requireValid(id(job) && id(project));
        let j = this.db.jobs.find(item => item.spec.pair === p.id && item.spec.job === job);
        if (j) requireValid(j.digest === digest && j.spec.project === project);
        if (type === 'state') {
            requireValid(j && !j.incoming && Array.isArray(body.events) && body.events.length > 0 && body.events.length <= 3);
            const events = body.events;
            for (const e of events) {
                requireValid(Number.isInteger(e.seq) && e.seq >= 1 && e.seq <= 4 && typeof e.status === 'string' &&
                    (done(e.status) || ['review', 'accepted', 'running'][e.seq - 1] === e.status) &&
                    (e.status === 'finished' ? e.seq >= 3 && text(e.result) : e.result === '') && e.resultHash === hash(e.result));
                if (e.seq === j.seq) requireValid(e.status === j.status && e.result === j.result);
            }
            const last = events[events.length - 1];
            if (last.seq <= j.seq) return;
            requireValid(!done(j.status));
            // The last event is also a full snapshot, including the result.
            j.status = last.status;
            j.seq = last.seq;
            j.result = last.result;
            if (done(j.status)) j.stopping = false;
            return;
        }

        requireValid((type === 'sync' || type === 'stop') && Number.isInteger(body.after) && body.after >= 0);
        requireValid(!p.model || p.incoming);
        const s = body.spec;
        requireValid(text(s.prompt) && Number.isSafeInteger(s.created) && s.created >= p.created - minute &&
            s.created <= this.now + minute && this.now < s.deadline + 7 * day);
        const expected = specification(p, this.peer(p), this.self, s.prompt, s.created, job, project);
        requireValid(JSON.stringify(s) === JSON.stringify(expected) && digest === hash(JSON.stringify(expected)));
        if (!j) {
            requireValid(this.db.jobs.length < 64);
            j = { spec: expected, digest, seq: 0, incoming: true, events: [] };
            this.db.jobs.push(j);
            this.advance(j, type === 'stop' || this.now >= s.deadline ? 'stopped' : 'review');
        } else {
            requireValid(j.incoming);
            if (type === 'stop' && !done(j.status)) this.advance(j, 'stopped');
            else this.snapshot(j, body.after);
        }
    }

    act(action, available = []) {
        const { type, peer } = action;
        const p = this.pair(action.pair);
        if (type === 'refresh') {
            for (const j of this.db.jobs)
                if (!j.disconnected && !j.incoming && !done(j.status) && this.now - j.checked >= minute) this.request(j);
            return;
        }
        if (type === 'invite') {
            requireValid(route(peer) && peer !== this.self && available.includes(peer) &&
                !this.db.pairs.some(item => this.peer(item) === peer) && this.db.pairs.length < 24);
            const link = { id: fresh(), created: this.now, a: this.self, b: peer, incoming: false, local: newKey() };
            this.db.pairs.push(link);
            this.queue(link, { type, created: this.now, operation: 'review-text', publicKey: link.local.x }, true);
            return;
        }
        requireValid(p);
        if (type === 'remove') return this.revoke(p, true);
        if (type === 'compare') {
            requireValid(p.incoming && !p.local);
            if (action.model !== undefined) {
                requireValid(modelId(action.model));
                p.model = action.model;
            }
            const local = newKey();
            code({ ...p, local }, this.room);
            p.local = local;
            // The model is bound into the comparison code. An ordinary pairing
            // cannot be upgraded by a job or a later change of settings.
            this.queue(p, { type: 'answer', publicKey: p.local.x, model: p.model }, true);
            return;
        }
        if (type === 'confirm') {
            requireValid(p.local && p.other && !p.mine && action.code === code(p, this.room));
            p.mine = fresh();
            this.queue(p, { type: 'confirm', proof: p.mine });
            return;
        }
        requireValid(this.ready(p));
        if (type === 'rename') {
            requireValid(typeof action.label === 'string' && action.label.length <= 32 && !/[\p{Cc}\p{Cf}]/u.test(action.label));
            p.label = action.label.trim();
            return;
        }
        if (type === 'send') {
            requireValid((!p.model || !p.incoming) && text(action.text) && this.db.jobs.length < 64);
            const spec = specification(p, this.self, this.peer(p), action.text, this.now);
            const j = { spec, digest: hash(JSON.stringify(spec)), seq: 0, status: 'waiting', incoming: false };
            this.db.jobs.push(j);
            return this.request(j);
        }
        const j = this.db.jobs.find(item => item.spec.pair === p.id && item.spec.job === action.job);
        requireValid(j && !done(j.status) && j.seq === action.seq && j.digest === action.digest &&
            j.spec.project === action.project);
        if (!j.incoming) {
            requireValid(type === 'stop' && !j.stopping);
            j.stopping = true;
            return this.request(j);
        }
        if (type === 'stop') return this.advance(j, 'stopped');
        requireValid(this.now < j.spec.deadline);
        if (type === 'accept' && j.status === 'review') return this.advance(j, 'accepted');
        if (type === 'start' && j.status === 'accepted') return this.advance(j, 'running');
        requireValid(['accepted', 'running'].includes(j.status));
        if (type === 'fail') return this.advance(j, 'failed');
        requireValid(type === 'finish' && text(action.text));
        this.advance(j, 'finished', action.text);
    }

    view(available) {
        const pairs = this.db.pairs.map(p => {
            const active = !!this.ready(p);
            const phase = active ? 'paired' : !p.local ? 'invite' : !p.other ? 'pending' : !p.mine ? 'compare' : 'confirming';
            return { id: p.id, peer: this.peer(p), label: p.label, phase, model: p.model,
                online: available.includes(this.peer(p)),
                expires: p.created + (active ? lifetime : invitation),
                code: phase === 'compare' || phase === 'confirming' ? code(p, this.room) : undefined };
        });
        return { pairs, available: available.filter(name => !pairs.some(p => p.peer === name)),
            warning: this.warning, jobs: this.db.jobs.map(j => ({
                pair: j.spec.pair, job: j.spec.job, project: j.spec.project, digest: j.digest, seq: j.seq,
                incoming: j.incoming, prompt: j.spec.prompt, result: j.result, deadline: j.spec.deadline,
                peer: j.incoming ? j.spec.from : j.spec.to, retainUntil: j.spec.deadline + 7 * day,
                status: j.stopping ? 'stopping' : j.status, ended: done(j.status) || !!j.disconnected
            })).reverse() };
    }
}

// Keep the application outbox separate from Ninja's delivery IDs. The host
// acknowledges each atomic journal replacement before any publication.
async function interact(input, api, save, now = Date.now()) {
    const { directory, self, room, action, journal } = input;
    function verify() {
        const session = api.readAgentSession(directory);
        requireValid(session && session.streamId === self && hash(session.room) === room);
        return session;
    }
    const session = verify();
    const work = new Work(journal ? JSON.parse(journal) : null, self, room, now);
    const available = session.connected === true && now - session.updatedAt < 20000 ?
        api.readPeersSnapshot(directory).filter(p => p?.connected === true && route(p.streamId) && p.streamId !== self &&
            Array.isArray(p.skills) && p.skills.includes('handoff-v1')).map(p => p.streamId) : [];
    work.expire();
    // p2p_read has a 50-item window. Use the public, non-consuming library
    // read so older mail for another client cannot hide new jobs.
    const mail = api.listInboxMessages(directory);
    for (const { envelope } of mail) work.receive(envelope);
    // A confirmation or invitation response may have arrived out of order.
    for (const { envelope } of mail) work.receive(envelope);
    const before = JSON.stringify(work.db);
    let applied = false;
    try { work.act(action, available); applied = true; }
    catch {
        work.db = JSON.parse(before);
        work.warning = 'The request changed or this action is unavailable. Review its current state.';
    }
    const db = work.db;
    const snapshot = JSON.stringify(db);
    requireValid(snapshot.length <= 4000000);
    if (journal !== snapshot) await save(snapshot);
    const count = db.pending.length;
    while (db.pending.length) {
        const next = db.pending[0];
        try {
            verify();
            const queued = api.queueAgentAction(directory, { kind: 'handoff', target: next.peer, request: next.request });
            db.sent.push({ packet: next.packet, delivery: queued.id, job: next.job, peer: next.peer, pair: next.pair });
            db.sent = db.sent.slice(-256);
            db.pending.shift();
        } catch {
            work.warning = 'Saved here. Check your Ninja session and refresh to retry delivery.';
            break;
        }
    }
    if (db.pending.length !== count) await save(JSON.stringify(db));
    return { ...work.view(available), applied };
}

// The Windows host supplies only the selected profile over an anonymous pipe.
async function main() {
    const lines = require('node:readline').createInterface({ input: process.stdin });
    const reader = lines[Symbol.asyncIterator]();
    const write = data => process.stdout.write(JSON.stringify(data) + '\n');
    const input = JSON.parse((await reader.next()).value);
    const api = await import('@vdoninja/ninja-p2p/agent-state');
    const view = await interact(input, api, async journal => {
        write({ journal });
        requireValid((await reader.next()).value === 'saved');
    });
    write({ view });
    lines.close();
    process.stdin.pause();
}

module.exports = { Work, prefix, hash, interact, modelId, text };
if (process.argv[1] === 'arcane-work-v1') main().catch(() => process.exit(1));
