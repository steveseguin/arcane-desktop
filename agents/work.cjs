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
const permits = (p, mode) => !!p?.model && (p.access === mode ||
    (mode==='live' && p.access==='vision') || (p.access==='both' && ['live','team'].includes(mode)));
const access = value => ['team', 'live', 'both', 'vision'].includes(value);
// One compact JPEG per live turn. Never accept a URL, file path or markup.
const photo = value => typeof value==='string' && value.length<=14000 && /^\/9j\/[a-zA-Z0-9+/]+={0,2}$/.test(value) &&
    Buffer.from(value,'base64').subarray(-2).equals(Buffer.from([255,217]));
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
    const grant = pair.model ? ['generate-text', pair.model, 256] : 'review-text';
    if (pair.access) grant.push(pair.access);
    const transcript = [prefix, room, pair.id, pair.created, pair.a, pair.b, grant,
        pair.incoming ? pair.other : pair.local.x, pair.incoming ? pair.local.x : pair.other];
    return Buffer.from(crypto.hkdfSync('sha256', shared, Buffer.from(hash(JSON.stringify(transcript)), 'hex'), purpose, 32));
}

function code(pair, room) {
    return derive(pair, room, 'compare').toString('hex').slice(0, 16).toUpperCase().match(/.{4}/g).join(' ');
}

function seal(secret, packet, content) {
    const iv = crypto.randomBytes(12);
    const cipher = crypto.createCipheriv('aes-256-gcm', secret, iv);
    cipher.setAAD(Buffer.from(packet));
    const body = Buffer.concat([cipher.update(JSON.stringify(content)), cipher.final()]);
    return encode(Buffer.concat([iv, body, cipher.getAuthTag()]));
}

function open(secret, packet, content) {
    const data = decode(content);
    const cipher = crypto.createDecipheriv('aes-256-gcm', secret, data.subarray(0, 12));
    cipher.setAAD(Buffer.from(packet));
    cipher.setAuthTag(data.subarray(-16));
    return JSON.parse(Buffer.concat([cipher.update(data.subarray(12, -16)), cipher.final()]).toString('utf8'));
}

function specification(pair, from, to, prompt, created, job = fresh(), project = fresh(), team) {
    let operation = pair.model ? 'generate-text' : 'review-text';
    let deadline = Math.min(created + day, pair.created + lifetime);
    if (team !== undefined) {
        const { writer, reviewer, secret, until } = team;
        requireValid(permits(pair, 'team') && route(writer) && route(reviewer) && key(secret) &&
            new Set([from, writer, reviewer]).size === 3 && [writer, reviewer].includes(to) &&
            Number.isSafeInteger(until) && until > created && until <= deadline);
        team = { writer, reviewer, secret, until };
        operation = to === writer ? 'write-revise' : 'review-draft';
        deadline = until;
    }
    return { version: 1, operation, pair: pair.id, from, to, job, project, parent: null,
        created, deadline, maxReplies: 1, maxCharacters: 2000, prompt, inputHash: hash(prompt), team };
}

// The controller shares a fresh secret inside the two encrypted requests.
// A participant can exchange only this job's draft and review with its partner.
const teamPrefix = 'Arcane Review v1 ';
function teamKey(s, room, sender) {
    const context = [room, s.from, s.job, s.project, s.inputHash, s.created, s.deadline,
        s.team.writer, s.team.reviewer, sender];
    return crypto.hkdfSync('sha256', decode(s.team.secret), Buffer.from(room), JSON.stringify(context), 32);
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
        const data = plain ? body : seal(derive(p, this.room, 'from/' + this.self), packet, { ...body, permit: p.theirs });
        const request = prefix + JSON.stringify({ pair: p.id, packet, data });
        requireValid(request.length <= 16000);
        // While the local queue is unavailable, a newer state snapshot or
        // stop request supersedes an unsent update for this same job.
        if (body.job) this.db.pending = this.db.pending.filter(m => m.direct || m.pair !== p.id || m.job !== body.job);
        this.db.pending.push({ packet, pair: p.id, job: body.job, peer: this.peer(p), request });
    }

    direct(j, type, value = '') {
        const s = j.spec, { writer, reviewer } = s.team;
        const peer = this.self === writer ? reviewer : writer;
        const packet = fresh();
        const data = seal(teamKey(s, this.room, this.self), packet, { type, value });
        const request = teamPrefix + JSON.stringify({ job: s.job, packet, data });
        requireValid(request.length <= 16000);
        this.db.pending = this.db.pending.filter(m => !m.direct || m.pair !== s.pair || m.job !== s.job);
        this.db.pending.push({ packet, pair: s.pair, job: s.job, direct: true, peer, request });
        j.lastDirect = this.now;
    }

    reviewPacket(from, request, stamp) {
        const { job, packet, data } = JSON.parse(request.slice(teamPrefix.length));
        requireValid(id(job) && id(packet) && typeof data === 'string');
        const j = this.db.jobs.find(j => j.incoming && j.spec.team && j.spec.job === job &&
            !j.disconnected && j.spec.deadline > this.now &&
            (j.spec.team.writer === this.self ? j.spec.team.reviewer : j.spec.team.writer) === from);
        if (!j) return; // The controller's request may still be in transit.
        const s = j.spec;
        const { type, value } = open(teamKey(s, this.room, from), packet, data);
        const writer = s.team.writer === this.self;
        if (type === 'stop') {
            if (!done(j.status)) this.advance(j, 'stopped');
        } else if (type === 'ready' && writer) {
            j.reviewerReady = true;
        } else if (type === 'draft' && !writer && text(value)) {
            requireValid(!j.draft || j.draft === value);
            j.draft = value;
            if (j.status === 'finished') this.direct(j, 'feedback', j.result);
        } else if (type === 'feedback' && writer && j.draft && text(value)) {
            requireValid(!j.feedback || j.feedback === value);
            j.feedback = value;
        } else requireValid(false);
        this.db.seen[stamp] = s.deadline;
    }

    stopPartner(j) {
        const other = this.db.jobs.find(i => i !== j && !i.incoming && i.spec.job === j.spec.job &&
            i.spec.project === j.spec.project && i.spec.team && !i.disconnected);
        if (other && !done(other.status) && !other.stopping) {
            other.stopping = true;
            this.request(other);
        }
    }

    revoke(p, notify) {
        this.db.pending = this.db.pending.filter(m => m.pair !== p.id);
        if (notify && this.ready(p)) this.queue(p, { type: 'revoke' });
        this.db.pairs = this.db.pairs.filter(item => item !== p);
        this.db.retired[p.id] = p.created + lifetime;
        // A remote revocation cannot erase a person's saved result.
        for (const j of this.db.jobs.filter(j => j.spec.pair === p.id)) {
            if (j.spec.team && !done(j.status)) {
                if (j.incoming) this.direct(j, 'stop');
                else this.stopPartner(j);
            }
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
            typeof request !== 'string' || request.length > 16000 ||
            !(request.startsWith(prefix) || request.startsWith(teamPrefix))) return;
        const stamp = hash(from + '\0' + request);
        if (this.db.seen[stamp]) return;
        try {
            if (request.startsWith(teamPrefix)) return this.reviewPacket(from, request, stamp);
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
                    if (data.access !== undefined) requireValid(data.model && access(data.access));
                    code({ ...p, other, model: data.model, access: data.access }, this.room);
                    p.other = other;
                    if (data.model) p.model = data.model;
                    if (data.access) p.access = data.access;
                } else {
                    if (!p.other || typeof data !== 'string') return;
                    const body = open(derive(p, this.room, 'from/' + from), packet, data);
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
        if (j.spec.team) {
            if (status === 'failed' || status === 'stopped') this.direct(j, 'stop');
            else if (j.spec.team.reviewer === this.self) {
                if (status === 'accepted') this.direct(j, 'ready');
                if (status === 'finished') this.direct(j, 'feedback', result);
            }
        }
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
            if (j.spec.team && ['failed', 'stopped'].includes(j.status)) this.stopPartner(j);
            return;
        }

        requireValid((type === 'sync' || type === 'stop') && Number.isInteger(body.after) && body.after >= 0);
        requireValid(!p.model || p.incoming);
        const s = body.spec;
        requireValid(text(s.prompt) && Number.isSafeInteger(s.created) && s.created >= p.created - minute &&
            s.created <= this.now + minute && this.now < s.deadline + 7 * day);
        const expected = specification(p, this.peer(p), this.self, s.prompt, s.created, job, project, s.team);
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
            for (const j of this.db.jobs) {
                if (!j.disconnected && !j.incoming && !done(j.status)) {
                    // One early state check after a local reconnect. request()
                    // keeps the job ID and advances checked before publication.
                    const resumed = Number.isSafeInteger(action.reconnected) && action.reconnected <= this.now &&
                        j.checked < action.reconnected && this.now - j.checked >= 3000 && available.includes(j.spec.to);
                    if (resumed || this.now - j.checked >= minute) this.request(j);
                }
                if (j.incoming && !j.disconnected && !done(j.status) && j.spec.team && this.now - j.lastDirect >= minute) {
                    if (j.spec.team.writer === this.self && j.draft && !j.feedback) this.direct(j, 'draft', j.draft);
                    if (j.spec.team.reviewer === this.self && !j.draft) this.direct(j, 'ready');
                }
            }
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
                if (action.access !== undefined) {
                    requireValid(access(action.access));
                    p.access = action.access;
                }
            }
            const local = newKey();
            code({ ...p, local }, this.room);
            p.local = local;
            // The model is bound into the comparison code. An ordinary pairing
            // cannot be upgraded by a job or a later change of settings.
            this.queue(p, { type: 'answer', publicKey: p.local.x, model: p.model, access: p.access }, true);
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
        // Keep the Desktop destination in the local journal only. Neither the
        // request specification nor any queued packet needs that identity.
        const { localProject, localRequest } = action;
        if ((type === 'send' || type === 'team') && (localProject !== undefined || localRequest !== undefined)) {
            requireValid(id(localProject) && id(localRequest) &&
                !this.db.jobs.some(j => j.localRequest === localRequest));
        }
        if (type === 'team') {
            const r = this.pair(action.reviewer);
            requireValid(r && r !== p && this.ready(r) && !p.incoming && !r.incoming && permits(p, 'team') &&
                permits(r, 'team') && text(action.text) && this.db.jobs.length <= 62);
            const job = fresh(), project = fresh();
            const team = { writer: p.b, reviewer: r.b, secret: encode(crypto.randomBytes(32)),
                until: Math.min(this.now + day, Math.min(p.created, r.created) + lifetime) };
            for (const link of [p, r]) {
                const spec = specification(link, this.self, link.b, action.text, this.now, job, project, team);
                const j = { spec, digest: hash(JSON.stringify(spec)), seq: 0, status: 'waiting', incoming: false,
                    localProject, localRequest };
                this.db.jobs.push(j);
                this.request(j);
            }
            return;
        }
        if (type === 'send') {
            requireValid((!p.model || !p.incoming) && text(action.text) && this.db.jobs.length < 64);
            const spec = specification(p, this.self, this.peer(p), action.text, this.now);
            const j = { spec, digest: hash(JSON.stringify(spec)), seq: 0, status: 'waiting', incoming: false,
                localProject, localRequest };
            this.db.jobs.push(j);
            return this.request(j);
        }
        const j = this.db.jobs.find(item => item.spec.pair === p.id && item.spec.job === action.job);
        requireValid(j && !done(j.status) && j.seq === action.seq && j.digest === action.digest &&
            j.spec.project === action.project);
        if (!j.incoming) {
            requireValid(type === 'stop' && !j.stopping);
            j.stopping = true;
            if (j.spec.team) this.stopPartner(j);
            return this.request(j);
        }
        if (type === 'stop') return this.advance(j, 'stopped');
        requireValid(this.now < j.spec.deadline);
        if (type === 'accept' && j.status === 'review') return this.advance(j, 'accepted');
        if (type === 'start' && j.status === 'accepted') return this.advance(j, 'running');
        requireValid(['accepted', 'running'].includes(j.status));
        if (type === 'fail') return this.advance(j, 'failed');
        if (j.spec.team) {
            requireValid(j.status === 'running');
            if (type === 'draft') {
                requireValid(j.spec.team.writer === this.self && j.reviewerReady && !j.draft && text(action.text));
                j.draft = action.text;
                return this.direct(j, 'draft', j.draft);
            }
            requireValid(j.draft && (j.spec.team.reviewer === this.self || j.feedback));
        }
        requireValid(type === 'finish' && text(action.text));
        this.advance(j, 'finished', action.text);
    }

    view(available) {
        const pairs = this.db.pairs.map(p => {
            const active = !!this.ready(p);
            const phase = active ? 'paired' : !p.local ? 'invite' : !p.other ? 'pending' : !p.mine ? 'compare' : 'confirming';
            return { id: p.id, peer: this.peer(p), label: p.label, phase, model: p.model,
                team: permits(p, 'team'), live: permits(p, 'live'), vision: permits(p,'vision'),
                online: available.includes(this.peer(p)),
                expires: p.created + (active ? lifetime : invitation),
                code: phase === 'compare' || phase === 'confirming' ? code(p, this.room) : undefined };
        });
        return { pairs, available: available.filter(name => !pairs.some(p => p.peer === name)),
            warning: this.warning, jobs: this.db.jobs.map(j => ({
                pair: j.spec.pair, job: j.spec.job, project: j.spec.project, digest: j.digest, seq: j.seq,
                incoming: j.incoming, prompt: j.spec.prompt, result: j.result, deadline: j.spec.deadline,
                localProject: j.localProject, localRequest: j.localRequest,
                role: j.spec.team && (j.spec.team.writer === j.spec.to ? 'writer' : 'reviewer'),
                partner: j.spec.team && (j.spec.team.writer === j.spec.to ? j.spec.team.reviewer : j.spec.team.writer),
                draft: j.draft, feedback: j.feedback, reviewerReady: j.reviewerReady,
                peer: j.incoming ? j.spec.from : j.spec.to, retainUntil: j.spec.deadline + 7 * day,
                status: j.stopping ? 'stopping' : j.status, ended: done(j.status) || !!j.disconnected
            })).reverse() };
    }
}

// Keep the application outbox separate from Ninja's delivery IDs. The host
// acknowledges each atomic journal replacement before any publication.
async function interact(input, api, save, now = Date.now(), observe) {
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
    // An aside can run during a live answer. Reconcile the existing mailbox
    // in memory only. Never flush the outbox, acknowledge mail or save keys.
    if (action.type === 'observe') {
        const { pairs, jobs } = work.view(available);
        return {
            connected: session.connected === true && now - session.updatedAt < 20000,
            pairs: pairs.filter(p => p.phase === 'paired').map(({ id, peer, label, online }) =>
                ({ id, peer, label, online })),
            jobs: jobs.map(({ pair, job, peer, localProject, incoming, status, role, ended }) =>
                ({ pair, job, peer, localProject, incoming, status, role, ended }))
        };
    }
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
    if (observe) observe(work, mail, available);
    return { ...work.view(available), applied };
}

// Live turns use separate directional keys and a fresh challenge for every
// question. Only Ninja handles these packets. They never enter the job journal.
const livePrefix = 'Arcane Live v1 ';
class LiveWire {
    constructor(api, directory) {
        this.api = api;
        this.directory = directory;
        this.seen = new Set();
    }
    // Ninja 0.3.1 writes a handoff file before delivery. A directory change
    // only shortens a wait. The public inbox API remains the source of truth,
    // including on filesystems without notifications and before first pairing.
    wait(ms) {
        if (!this.watcher) {
            try {
                const folder = require('node:path').join(this.directory,'handoffs');
                this.watcher = require('node:fs').watch(folder,{persistent:false},(_,file)=>{
                    if (!file || file.endsWith('.json')) this.wake?.();
                });
                this.watcher.on('error',()=>this.close());
            } catch { /* polling fallback */ }
        }
        return new Promise(resolve=>{
            const timer=setTimeout(()=>this.wake(),ms);
            this.wake=()=>{ clearTimeout(timer); this.wake=null; resolve(); };
        });
    }
    close() {
        this.watcher?.close();
        this.watcher=null;
        this.wake?.();
    }
    send(work, p, frame) {
        const session = this.api.readAgentSession(this.directory);
        requireValid(session?.streamId === work.self && hash(session.room) === work.room &&
            permits(p, 'live') && work.ready(p));
        const packet = fresh(), at = Date.now();
        const data = seal(derive(p, work.room, 'live/' + work.self), packet + at, { ...frame, permit:p.theirs });
        const request = livePrefix + JSON.stringify({pair:p.id, packet, at, data});
        requireValid(request.length <= 31000);
        this.api.queueAgentAction(this.directory, { kind:'handoff', target:work.peer(p), request });
    }
    read(work, mail, incoming) {
        const frames = [];
        for (const { envelope:e } of mail) {
            const value = e?.payload?.request;
            if (e?.type !== 'handoff' || e.to !== work.self || typeof value !== 'string' ||
                !value.startsWith(livePrefix) || value.length > 31000) continue;
            try {
                const {pair,packet,at,data} = JSON.parse(value.slice(livePrefix.length));
                const p = work.pair(pair);
                if (!permits(p,'live') || !work.ready(p) || p.incoming !== incoming ||
                    e.from?.streamId !== work.peer(p) || !id(packet) || !Number.isSafeInteger(at) ||
                    Math.abs(work.now-at)>10000 || this.seen.has(packet)) continue;
                const f = open(derive(p, work.room, 'live/' + work.peer(p)), packet + at, data);
                if (f.permit !== p.mine || !id(f.call)) continue;
                this.seen.add(packet);
                if (this.seen.size > 2048) this.seen.delete(this.seen.values().next().value);
                frames.push({...f, pair:p.id});
            } catch { /* unrelated or malformed traffic */ }
        }
        return frames;
    }
}

async function liveAsk(input, api, update, signal) {
    const {directory, self, room, journal, action} = input;
    const work = new Work(JSON.parse(journal), self, room);
    const p = work.pair(action.pair);
    requireValid(permits(p,'live') && !p.incoming && work.ready(p) && text(action.text));
    if (action.image!=null) requireValid(permits(p,'vision') && photo(action.image));
    const wire = new LiveWire(api,directory);
    const call = fresh(), end = Date.now()+130000;
    let last = Date.now(), sent = 0, challenge, answer = '', closed = false;
    const send = (type, value) => wire.send(work,p,{type,call,challenge,value});
    try {
        while (!signal.aborted && Date.now()<end && Date.now()-last<8500) {
            work.now = Date.now();
            const session = api.readAgentSession(directory);
            if (!session?.connected || session.streamId !== self || hash(session.room) !== room ||
                work.now-session.updatedAt>20000 || !work.ready(p)) break;
            const mail = api.listInboxMessages(directory);
            for (const {envelope} of mail) work.receive(envelope);
            if (!work.pair(p.id)) break;
            if (!sent) { send('open'); sent=work.now; }
            for (const frame of wire.read(work,mail,false)) {
                if (frame.call !== call || frame.pair !== p.id) continue;
                if (frame.type === 'busy') { closed=true; return 'busy'; }
                if (frame.type === 'offer' && !challenge && id(frame.challenge)) {
                    challenge = frame.challenge;
                    send('ask',action.image==null ? action.text : {text:action.text,image:action.image});
                    sent=last=work.now;
                    continue;
                }
                if (!challenge || frame.challenge !== challenge) continue;
                last=work.now;
                if (frame.type === 'failed') { closed=true; return 'failed'; }
                if (!['part','done'].includes(frame.type) || !text(frame.value)) continue;
                if (answer.startsWith(frame.value) && frame.value.length<answer.length) continue;
                requireValid(frame.value.startsWith(answer));
                if (answer !== frame.value) update(answer=frame.value);
                if (frame.type === 'done') { closed=true; return 'done'; }
            }
            if (challenge && work.now-sent>=1500) { send('ping'); sent=work.now; }
            await wire.wait(100);
        }
        return 'interrupted';
    } finally {
        wire.close();
        if (!closed) try { send('cancel'); } catch { /* the host also expires an unanswered lease */ }
    }
}

// The Windows host supplies only the selected profile over an anonymous pipe.
async function main(api) {
    const lines = require('node:readline').createInterface({ input: process.stdin });
    const reader = lines[Symbol.asyncIterator]();
    const write = data => process.stdout.write(JSON.stringify(data) + '\n');
    const input = JSON.parse((await reader.next()).value);
    if (input.action.type === 'live') {
        const stop = new AbortController();
        lines.on('close', () => stop.abort());
        void reader.next().then(() => stop.abort());
        const status = await liveAsk(input,api,part => write({part}),stop.signal);
        write({view:{status}});
        lines.close();
        process.stdin.pause();
        return;
    }
    const view = await interact(input, api, async journal => {
        write({ journal });
        requireValid((await reader.next()).value === 'saved');
    });
    write({ view });
    lines.close();
    process.stdin.pause();
}

module.exports = { Work, prefix, hash, interact, modelId, text, photo, LiveWire, liveAsk, main };
