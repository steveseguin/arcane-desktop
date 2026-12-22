// Independent worker journals and a shared loopback model. Route messages by
// target only. The controller does not run between acceptance and retrieval.
'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const http = require('node:http');
const { setTimeout: wait } = require('node:timers/promises');
const { Work, hash, liveAsk } = require('../agents/work.cjs');
const { Worker, Journal, chatStream } = require('../agents/worker.cjs');

async function exercise(folder, server, calls) {
    const model = 'test-shared';
    const room = 'private';
    const boxes = { desk: [], pen: [], editor: [], manual: [] };
    const api = {
        readAgentSession: streamId => ({ streamId, room, connected: true, updatedAt: Date.now() }),
        readPeersSnapshot: who => Object.keys(boxes).filter(id => id !== who).map(streamId =>
            ({ streamId, connected: true, skills: ['handoff-v1'] })),
        listInboxMessages: who => boxes[who],
        queueAgentAction(from, item) {
            assert(!item.request.includes('penguin'));
            boxes[item.target].push({ envelope: { type: 'handoff', to: item.target,
                from: { streamId: from }, payload: item } });
            return { id: 'queued' };
        }
    };
    const desk = new Work(null, 'desk', hash(room));
    const pair = peer => desk.view([]).pairs.find(p => p.peer === peer);
    const workers = {};
    function send(action = {type:'refresh'}) {
        desk.now = Date.now();
        for (const { envelope } of boxes.desk) desk.receive(envelope);
        desk.act(action, Object.keys(boxes));
        for (const {peer, request} of desk.db.pending.splice(0)) api.queueAgentAction('desk', {target:peer, request});
    }
    function worker(directory) {
        const config = {directory, model, port: server.address().port};
        const store = new Journal(path.join(folder, directory), JSON.stringify(config));
        return workers[directory] = new Worker(config, api, store, () => {});
    }
    async function pairWith(peer, extra) {
        const w = worker(peer);
        send({type:'invite',peer});
        await w.tick('pair desk' + extra);
        send();
        const {id,code} = pair(peer);
        send({type:'confirm',pair:id,code});
        await w.tick('confirm desk ' + code);
        send();
        assert.equal(pair(peer).phase,'paired');
    }
    const team = (reviewer = 'editor', extra = {}) => send({type:'team',pair:pair('pen').id,
        reviewer:pair(reviewer).id, text:'Describe a penguin.', ...extra});
    const jobs = () => desk.view([]).jobs.slice(0,2);
    try {
        await pairWith('pen',' both');
        await pairWith('editor',' team');
        await pairWith('manual','');
        assert.throws(() => team('manual'));
        assert.throws(() => team('pen'));
        const changed = structuredClone(desk.db);
        changed.pairs[0].access = 'live';
        changed.pairs[0].mine = undefined;
        const original = structuredClone(changed);
        original.pairs[0].access = 'both';
        assert.notEqual(new Work(original,'desk',hash(room)).view([]).pairs[0].code,
            new Work(changed,'desk',hash(room)).view([]).pairs[0].code);
        console.log('PASS both grants and distinct workers required, capabilities bound to comparison');
        const localGrant = {localProject:'c'.repeat(32),localRequest:'d'.repeat(32)};
        team('editor',localGrant);
        const pen = workers.pen, editor = workers.editor;
        await pen.tick();
        assert.equal(calls.length,0);
        await editor.tick();
        send();
        assert(jobs().every(j => j.status === 'accepted'));
        assert(jobs().every(j => j.localProject===localGrant.localProject && j.localRequest===localGrant.localRequest));
        for (const peer of [pen,editor]) assert(!peer.store.read().journal.includes(localGrant.localProject));
        assert.throws(()=>team('editor',localGrant));
        // Restart after the draft is committed. A model request alone can
        // still be in flight, in which case recovery may retry that step.
        const savedDraft = () => JSON.parse(pen.store.read().journal).jobs[0]?.draft;
        for (let i=0; i<200 && !savedDraft(); i++) { await pen.tick(); await wait(10); }
        assert.equal(savedDraft(),'penguin draft');
        assert.equal(calls.length,1);
        pen.stop();
        pen.store.close();
        const restarted = worker('pen');
        for (let i=0; i<80; i++) {
            await editor.tick();
            await restarted.tick();
            if (calls.length===3 && !restarted.current) break;
            await wait(10);
        }
        assert.equal(calls.length,3);
        assert.match(calls[1], /penguin draft/);
        assert.match(calls[2], /penguin feedback/);
        send();
        assert(jobs().every(j => j.status === 'finished'));
        assert.equal(jobs().find(j => j.role==='writer').result,'penguin final');
        for (const box of Object.values(boxes)) box.push(...box.slice().reverse());
        await editor.tick();
        await restarted.tick();
        send();
        assert.equal(calls.length,3);
        console.log('PASS direct draft, feedback and single revision, offline controller, restart and replay');
        team();
        await restarted.tick();
        await editor.tick();
        send();
        send({...jobs()[0],type:'stop'});
        await restarted.tick();
        await editor.tick();
        send();
        assert(jobs().every(j=>j.status==='stopped'));
        team();
        await restarted.tick();
        await editor.tick();
        await editor.tick('unpair desk');
        await restarted.tick();
        send();
        assert.equal(calls.length,3);
        assert(jobs().every(j=>j.ended));
        console.log('PASS stopping one role and revoking one grant stop both participants');
        const input = { self:'desk', room:hash(room), directory:'desk', journal:JSON.stringify(desk.db),
            action:{type:'live',pair:pair('pen').id,text:'Live penguin?'} };
        const parts = [];
        const stop = new AbortController();
        await assert.rejects(liveAsk({...input,action:{...input.action,pair:pair('manual').id}},api,()=>{},stop.signal));
        await restarted.tick(); // Finish any outstanding stop receipt first.
        let polling = true;
        const poll = (async()=>{
            while (polling) { await restarted.tick(); await wait(15); }
        })();
        try {
            const saved = restarted.store.read().journal;
            const reply = () => liveAsk(input,api,s=>parts.push(s),stop.signal);
            assert.equal(await reply(),'done');
            assert.deepEqual(parts,['Hello','Hello penguin']);
            assert.equal(hash(restarted.store.read().journal),hash(saved));
            assert.equal(calls.length,4);
            server.truncate = true;
            assert.equal(await reply(),'failed');
            server.truncate = false;
            server.hold = true;
            const pending = reply();
            for(let i=0;i<120 && calls.length<6;i++) await wait(15);
            assert.equal(calls.length,6);
            assert.equal(await reply(),'busy');
            const {signal} = restarted.live.controller;
            stop.abort();
            assert.equal(await pending,'interrupted');
            await wait(100);
            assert(signal.aborted);
            assert.equal(restarted.live,null);
            assert.equal(calls.length,6);
            console.log('PASS incremental text, private reasoning, live stop, busy, truncation and no journal');
        } finally { polling=false; await poll; }
        // Replay all recorded live frames against a fresh host. An old request
        // cannot answer a fresh local challenge.
        restarted.stop();
        restarted.store.close();
        const fresh = worker('pen');
        await fresh.tick();
        await wait(50);
        assert.equal(calls.length,6);
        assert(!fresh.live?.started);
        console.log('PASS an old live turn cannot start after a worker restart');
    } finally {
        for (const w of Object.values(workers)) { w.stop(); w.store.close(); }
    }
}

async function run() {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'arcane-collab-'));
    const calls = [];
    const server = http.createServer(async (req,res) => {
        if (req.url === '/v1/models') return res.end(JSON.stringify({data:[{id:'test-shared'}]}));
        let input = '';
        for await (const part of req) input += part;
        const body = JSON.parse(input);
        assert.equal(body.model,'test-shared');
        assert.equal(body.max_tokens,256);
        calls.push(body.messages[0].content);
        if (body.stream) {
            res.writeHead(200,{'Content-Type':'text/event-stream'});
            const event = (content,finish_reason=null) => 'data: ' + JSON.stringify({choices:[{delta:{content},finish_reason}]})+'\r\n\r\n';
            const data = ': ping\n\n'+event('<thi')+event('nk>private</think>')+event('Hello');
            res.write(data.slice(0,18));
            res.write(data.slice(18));
            if (server.hold) return;
            if (server.truncate) return res.end();
            await wait(350);
            return res.end(event(' penguin')+event('','stop')+'data: [DONE]\n\n');
        }
        if (calls.length===1) await wait(60); // Force request arrival and draft persistence into different ticks.
        const content = ['penguin draft','penguin feedback','penguin final'][calls.length-1];
        res.end(JSON.stringify({choices:[{finish_reason:'stop',message:{content}}]}));
    });
    await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));
    try { await exercise(folder,server,calls); }
    finally {server.close(); server.closeAllConnections(); fs.rmSync(folder,{recursive:true, force:true});}
}
const partial = chatStream(()=>assert.fail('Unexpected private content'));
partial.push('data: {"choices":[{"delta":{"reasoning_content":"private"}}]}\n');
assert.throws(()=>partial.end());
run().catch(error=>{console.error(error); process.exitCode=1;});
