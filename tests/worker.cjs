// Two local mailboxes, a real SQLite journal and a loopback-only model fixture.
'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const http = require('node:http');
const os = require('node:os');
const path = require('node:path');
const { setTimeout: wait } = require('node:timers/promises');
const { Work, hash } = require('../agents/work.cjs');
const { Worker, Journal } = require('../agents/worker.cjs');

async function check(folder, server, requests) {
    const model = 'test-local';
    const config = { directory: folder, port: server.address().port, model };
    const profile = JSON.stringify(config);
    const room = 'fixture';
    const desk = new Work(null, 'desk', hash(room));
    const mail = [];
    const api = {
        readAgentSession: () => ({ streamId: 'studio', connected: true, room, updatedAt: Date.now() }),
        readPeersSnapshot: () => [],
        listInboxMessages: () => mail,
        queueAgentAction(_, item) {
            desk.receive({ type: 'handoff', to: 'desk', payload: item, from: { streamId: 'studio' } });
            return { id: 'queued' };
        }
    };
    function send(action) {
        desk.now = Date.now();
        desk.act(action, ['studio']);
        for (const item of desk.db.pending.splice(0)) mail.push({ envelope: {
            type: 'handoff', to: 'studio', payload: item, from: { streamId: 'desk' }
        } });
    }
    const journal = new Journal(folder, profile);
    assert.throws(() => new Journal(folder, profile));
    const worker = new Worker(config, api, journal, () => {});
    const tick = line => worker.tick(line);
    const pair = () => desk.view([]).pairs[0];
    const job = () => desk.view([]).jobs[0];
    const ask = text => send({ type: 'send', pair: pair().id, text });
    async function until(status) {
        for (let i = 0; i < 80; i++) {
            await tick();
            if (job()?.status === status) return;
            await wait(10);
        }
        assert.fail('Expected ' + status + ', got ' + job()?.status);
    }
    try {
        // Import a human-only pairing. Running the worker must never upgrade it.
        send({ type: 'invite', peer: 'studio' });
        const first = pair().id;
        await worker.sync({ type: 'compare', pair: first });
        const manual = { type: 'confirm', pair: first, code: pair().code };
        send(manual);
        await worker.sync(manual);
        ask('For human review.');
        await tick();
        assert.equal(job().status, 'review');
        assert.equal(worker.current, undefined);
        assert.equal(requests.length, 0);
        await tick('unpair desk');
        console.log('PASS ordinary human pairing never schedules inference');

        send({ type: 'invite', peer: 'studio' });
        await tick('pair desk');
        assert.equal(pair().model, model);
        const code = pair().code;
        const copy = structuredClone(desk.db);
        copy.pairs[0].model = 'other';
        assert.notEqual(new Work(copy, 'desk', hash(room)).view([]).pairs[0].code, code);
        send({ type: 'confirm', pair: pair().id, code });
        await tick('confirm desk wrong');
        assert.equal(pair().phase, 'confirming');
        await tick('confirm desk ' + code);
        assert.equal(pair().phase, 'paired');
        const local = new Work(JSON.parse(journal.read().journal), 'studio', hash(room));
        assert.throws(() => local.act({ type: 'send', pair: pair().id, text: 'reverse' }));
        console.log('PASS model-bound comparison, two confirmations, exclusive journal, one direction');

        await tick('pause');
        ask('Please answer.');
        await until('review');
        assert.equal(requests.length, 0);
        await tick('resume');
        await until('finished');
        assert.equal(job().result, 'Four');
        for (let i = 0; i < 3; i++) await tick();
        assert.equal(requests.length, 1);
        assert.deepEqual(requests[0], { model, max_tokens: 256, stream: false,
            messages: [{ role: 'user', content: 'Please answer.' }] });
        console.log('PASS pause, resume, one local text call, final text only, no replay');

        server.missing = true;
        ask('Other model?');
        await until('failed');
        assert.equal(requests.length, 1);
        server.missing = false;
        server.redirect = true;
        ask('Redirect?');
        await until('failed');
        server.redirect = false;
        assert.equal(requests.length, 1);
        console.log('PASS missing model and API redirect never fall back');

        server.hold = true;
        ask('Stop this.');
        await until('running');
        for (let i = 0; requests.length < 2 && i < 60; i++) await wait(10);
        assert.equal(requests.length, 2);
        const signal = worker.current.controller.signal;
        send({ ...job(), type: 'stop' });
        await until('stopped');
        assert(signal.aborted);
        for (let i = 0; i < 6; i++) ask('Pending ' + i);
        for (let i = 0; i < 7; i++) await tick();
        const states = desk.view([]).jobs;
        assert.equal(states.filter(j => j.status === 'running').length, 1);
        assert.equal(states.filter(j => j.status === 'accepted').length, 3);
        assert.equal(states.filter(j => j.status === 'review').length, 2);
        const running = worker.current.controller.signal;
        await tick('unpair desk');
        assert(running.aborted);
        assert.equal(pair(), undefined);
        assert.equal(worker.current, null);
        console.log('PASS remote stop, one active job, three queued, revocation cancels work');
    } finally { worker.stop(); journal.close(); }
    assert.throws(() => new Journal(folder, 'other'), /different sidecar/);
}

async function openingPhrase() {
    const frames=[], sent=[];
    let push;
    const live={
        mailbox:{work:{pair:id=>id},mail:[]},
        config:{model:'test',generate:async (_,q,signal,update)=>{
            push=update;
            await new Promise(resolve=>signal.addEventListener('abort',resolve,{once:true}));
        }},
        wire:{send:(_,id,f)=>sent.push(f),read:()=>frames.splice(0)},
        endLive:Worker.prototype.endLive
    };
    const tick=()=>Worker.prototype.liveStep.call(live,{pairs:[{id:'p',live:true,phase:'paired',model:'test',online:true}]});
    frames.push({pair:'p',call:'one',type:'open'});
    tick();
    frames.push({pair:'p',call:'one',type:'ask',value:'Question',challenge:sent[0].challenge});
    tick();
    push('Yes'); tick();
    push('Yes. The'); tick();
    push('Yes. The test is'); tick();
    assert.deepEqual(sent.filter(f=>f.type==='part').map(f=>f.value),['Yes','Yes. The']);
    frames.push({pair:'p',call:'one',type:'cancel'});
    tick();
    push('Late audio.'); tick();
    assert.equal(sent.length,3);
    console.log('PASS first speakable phrase bypasses batching once and late output stays cancelled');
}

async function run() {
    await openingPhrase();
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'arcane-owner-'));
    const requests = [];
    const server = http.createServer(async (req, res) => {
        assert.equal(req.headers.authorization, undefined);
        if (req.url === '/v1/models') {
            if (server.redirect) return res.writeHead(307, { Location: '/v1/chat/completions' }).end();
            return res.end(JSON.stringify({ data: [{ id: server.missing ? 'other' : 'test-local' }] }));
        }
        assert.equal(req.url, '/v1/chat/completions');
        let data = '';
        for await (const part of req) data += part;
        requests.push(JSON.parse(data));
        if (!server.hold) res.end(JSON.stringify({ choices: [{ finish_reason: 'stop',
            message: { content: '<think>private</think>Four' } }] }));
    });
    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    try { await check(folder, server, requests); }
    finally {
        server.close();
        server.closeAllConnections();
        fs.rmSync(folder, { recursive: true, force: true });
    }
}
run().catch(error => { console.error(error); process.exitCode = 1; });
