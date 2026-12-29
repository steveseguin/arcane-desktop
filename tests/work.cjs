// Deterministic clock, real key agreement and authenticated messages. Every
// interaction opens a fresh journal, including after a simulated power loss.
'use strict';
const assert = require('node:assert/strict');
const { Work, interact, prefix, hash } = require('../agents/work.cjs');
const minute = 60000, day = 1440 * minute;
let now = 1800000000000;
const room = hash('fixture');
let serial = 0;

class Machine {
    constructor(name, other) {
        this.name = name;
        this.other = other;
        this.inbox = [];
        this.outgoing = [];
        this.api = {
            readAgentSession: () => ({ room: 'fixture', streamId: this.name, connected: true, updatedAt: now }),
            readPeersSnapshot: () => [{ streamId: this.other, connected: true, skills: ['handoff-v1'] }],
            listInboxMessages: () => this.inbox,
            queueAgentAction: (_, item) => {
                if (this.offline) throw new Error('offline');
                assert(this.state.pending.some(p => p.request === item.request), 'commit intent before sending');
                const id = String(++serial);
                this.outgoing.push({ envelope: { id, type: 'handoff', to: item.target,
                    from: { streamId: this.name }, payload: { request: item.request } } });
                return { id };
            }
        };
    }
    get state() { return JSON.parse(this.journal); }
    get link() { return this.view.pairs[0]; }
    get job() { return this.view.jobs[0]; }
    async run(type = 'refresh', args = {}, crash = '') {
        let writes = 0;
        const action = { pair: this.view?.pairs[0]?.id, ...args, type };
        this.view = await interact({ journal: this.journal, self: this.name, room, action }, this.api, async journal => {
            writes++;
            if (crash === 'before' || (crash === 'queued' && writes === 2)) throw new Error('power loss');
            this.journal = journal;
            if (crash === 'saved') throw new Error('power loss');
        }, now);
    }
    deliver(target) { target.inbox.push(...this.outgoing.splice(0)); }
    // Produce an authentic message with an application-level conflict.
    forgeForTest(body) {
        const work = new Work(this.state, this.name, room, now);
        work.queue(work.db.pairs[0], body);
        this.journal = JSON.stringify(work.db);
    }
}

async function pair() {
    const a = new Machine('desk', 'studio'), b = new Machine('studio', 'desk');
    await a.run('invite', { peer: b.name });
    a.deliver(b);
    await b.run();
    assert.equal(b.link.phase, 'invite');
    await b.run('compare');
    b.deliver(a);
    await a.run();
    assert.equal(a.link.code, b.link.code);
    await a.run('confirm', { code: 'wrong' });
    assert.equal(a.link.phase, 'compare');
    await a.run('confirm', { code: a.link.code });
    a.deliver(b);
    await b.run('send', { text: 'too soon' });
    assert.equal(b.view.jobs.length, 0);
    await b.run('confirm', { code: b.link.code });
    b.deliver(a);
    await a.run('rename', { label: 'Studio PC' });
    assert.equal(a.link.label, 'Studio PC');
    assert.equal(a.link.phase, 'paired');
    assert.equal(b.link.phase, 'paired');
    return [a, b];
}

async function run() {
    {
        const [desk, host] = await pair();
        const task = { text: 'Summarize the selected notes.', localProject: 'a'.repeat(32), localRequest: 'b'.repeat(32) };
        await desk.run('send', { ...task, localProject: '../folder' });
        assert.equal(desk.view.applied, false);
        assert.equal(desk.view.jobs.length, 0);
        await assert.rejects(desk.run('send', task, 'saved'), /power loss/);
        const observe = () => interact({ journal: desk.journal, self: desk.name, room, action: { type: 'observe' } },
            desk.api, () => assert.fail('an aside must never write the journal'), now);
        const pending = await observe();
        assert.equal(pending.jobs[0].status, 'waiting');
        assert.equal(desk.outgoing.length, 0, 'no retry of a queued send while checking progress');
        await desk.run('send', task);
        assert.equal(desk.view.applied, false);
        assert.equal(desk.view.jobs.length, 1);
        const { job } = desk.job;
        assert.notEqual(desk.job.project, task.localProject);
        assert(!JSON.stringify(desk.state.jobs[0].spec).includes(task.localProject));
        desk.deliver(host);
        await host.run();
        assert.equal(host.job.prompt, task.text);
        assert(!host.journal.includes(task.localProject) && !host.journal.includes(task.localRequest));
        await host.run('accept', host.job);
        await host.run('finish', { ...host.job, text: 'Only the summary.' });
        host.deliver(desk);
        const summary = await observe();
        assert.equal(summary.jobs[0].status, 'finished');
        assert.equal(summary.jobs[0].localProject, task.localProject);
        assert.equal(desk.job.status, 'waiting');
        assert.equal(desk.outgoing.length, 0);
        assert(!JSON.stringify(summary).includes('Only the summary.'));
        assert(!JSON.stringify(summary).includes(task.text));
        console.log('PASS read-only progress sees new mail without saving, sending or disclosing task content');
        await desk.run();
        await desk.run();
        assert.equal(desk.job.job, job);
        assert.equal(desk.job.localRequest, task.localRequest);
        assert.equal(desk.job.localProject, task.localProject);
        assert.equal(desk.job.result, 'Only the summary.');
        console.log('PASS local project association survives a lost acknowledgement and restart without reaching peers');
    }
    {
        const [desk, host] = await pair();
        await desk.run('send', {text:'Which day?'});
        desk.deliver(host);
        await host.run();
        await host.run('accept', host.job);
        await host.run('finish', {...host.job,text:'Tuesday'});
        host.outgoing.length = 0; // Lost all responses while disconnected.
        const reconnected = ++now;
        await desk.run('refresh',{reconnected});
        assert.equal(desk.outgoing.length,0);
        now += 3100;
        await desk.run('refresh',{reconnected});
        await desk.run('refresh',{reconnected});
        assert.equal(desk.outgoing.length,1);
        desk.deliver(host);
        await host.run();
        assert.equal(host.view.jobs.length,1);
        host.deliver(desk);
        await desk.run('refresh',{reconnected});
        assert.equal(desk.job.result,'Tuesday');
        assert.equal(desk.outgoing.length,0);
        console.log('PASS one reconnect check recovers a lost reply without a second job');
    }
    const [a, b] = await pair();
    assert.throws(() => new Work(a.state, 'other', room, now));
    assert.throws(() => new Work(a.state, 'desk', hash('other'), now));
    await assert.rejects(interact({ self: a.name, room: hash('other'), action: {} }, a.api, () => {}));
    console.log('PASS two confirmations, comparison, local name and profile isolation');

    const prompt = { text: 'Help plan the school fair.' };
    await assert.rejects(a.run('send', prompt, 'before'), /power loss/);
    assert.equal(a.outgoing.length, 0);
    assert.equal(a.state.jobs.length, 0);
    await assert.rejects(a.run('send', prompt, 'saved'), /power loss/);
    assert.equal(a.outgoing.length, 0);
    const immutable = a.state.jobs[0];
    await a.run();
    assert.equal(a.job.job, immutable.spec.job);
    assert.notEqual(a.state.sent.at(-1).delivery, a.job.job);
    const packet = a.outgoing[0];
    assert(!packet.envelope.payload.request.includes(prompt.text));
    b.inbox.push(...Array.from({ length: 60 }, () => ({ envelope: { type: 'event' } })));
    const altered = structuredClone(packet);
    const data = JSON.parse(altered.envelope.payload.request.slice(prefix.length));
    data.data = (data.data[0] === 'A' ? 'B' : 'A') + data.data.slice(1);
    altered.envelope.payload.request = prefix + JSON.stringify(data);
    b.inbox.push(altered);
    await b.run();
    assert.equal(b.view.jobs.length, 0);
    b.inbox.pop();
    const changedKey = b.state;
    changedKey.pairs[0].other = changedKey.pairs[0].local.x;
    const changed = new Work(changedKey, 'studio', room, now);
    changed.receive(packet.envelope);
    assert.equal(changed.db.jobs.length, 0);
    a.deliver(b);
    await b.run();
    const review = b.job;
    assert.equal(review.status, 'review');
    await b.run('accept', { ...review, project: '0'.repeat(32) });
    assert.equal(b.job.status, 'review');
    await assert.rejects(b.run('accept', review, 'queued'), /power loss/);
    assert.equal(b.state.jobs[0].status, 'accepted');
    await b.run('accept', review);
    assert(b.view.warning);
    assert.equal(b.job.seq, 2);
    assert.equal(b.outgoing.at(-2).envelope.payload.request, b.outgoing.at(-1).envelope.payload.request);
    b.inbox.push(packet);
    await b.run();
    assert.equal(b.view.jobs.length, 1);
    console.log('PASS before and after save, lost queue reply, repeated acceptance, tamper and key change');

    const spec = immutable.spec;
    for (const modification of [{ operation: 'generate-text' }, { prompt: 'different', inputHash: hash('different') },
        { maxReplies: 10 }, { project: 'a'.repeat(32) }, { deadline: spec.deadline + day }]) {
        const forged = { ...spec, ...modification };
        if (modification.operation || modification.maxReplies || modification.deadline) forged.job = 'b'.repeat(32);
        a.forgeForTest({ type: 'sync', job: forged.job, project: forged.project, digest: hash(JSON.stringify(forged)),
            after: 0, spec: forged });
        await a.run();
        a.deliver(b);
        await b.run();
        assert(b.view.warning);
        assert.equal(b.view.jobs.length, 1);
        assert.equal(b.job.prompt, prompt.text);
    }
    console.log('PASS changed payload, project, operation, deadline and budget rejected');

    await b.run('start', b.job);
    b.offline = true;
    const finish = { ...b.job, text: 'Saturday' };
    await b.run('finish', finish);
    assert.equal(b.state.pending.length, 1);
    const result = b.job;
    assert.equal(result.status, 'finished');
    b.offline = false;
    await b.run('finish', { ...finish, text: 'Sunday' });
    assert.equal(b.job.result, 'Saturday');
    const delayed = b.outgoing.splice(0);
    now += 2 * minute;
    await a.run(); // no events seen yet, request a snapshot
    a.deliver(b);
    await b.run();
    b.deliver(a);
    await a.run();
    assert.equal(a.job.result, 'Saturday');
    assert.equal(a.job.seq, 4);
    a.inbox.push(...delayed.reverse());
    await a.run();
    assert.equal(a.job.result, 'Saturday');
    assert.equal(a.job.status, 'finished');
    assert.equal(a.view.jobs.length, 1);
    console.log('PASS one saved result, missed history, offline restart and out-of-order recovery');

    await a.run('send', prompt);
    await a.run('stop', a.job);
    assert.equal(a.job.status, 'stopping');
    a.outgoing.reverse();
    a.deliver(b);
    await b.run();
    assert.equal(b.job.status, 'stopped');
    b.deliver(a);
    await a.run();
    assert.equal(a.job.status, 'stopped');
    await a.run('send', prompt);
    a.deliver(b);
    await b.run();
    now += day + 1;
    await b.run('accept', b.job);
    assert.equal(b.job.status, 'stopped');
    await b.run('remove');
    assert.equal(b.state.pairs.length, 0);
    assert(!b.journal.includes('"local"'));
    b.deliver(a);
    await a.run();
    assert.equal(a.view.pairs.length, 0);
    assert.equal(a.view.jobs.at(-1).result, 'Saturday');
    now += 8 * day;
    await a.run();
    assert.equal(a.view.jobs.length, 0);
    console.log('PASS stop before original delivery, expired approval, revocation and retention');

    const [c, d] = await pair();
    now += 30 * day;
    await c.run('send', prompt);
    assert.equal(c.view.jobs.length + c.view.pairs.length, 0);
    await d.run('invite', { peer: 'desk' });
    now += 11 * minute;
    d.deliver(c);
    await c.run();
    assert.equal(c.view.pairs.length, 0);
    console.log('PASS expired grants and invitations cannot start work');
}
run().catch(error => { console.error(error); process.exitCode = 1; });
