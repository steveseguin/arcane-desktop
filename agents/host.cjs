// Private pipe between Desktop and its text worker. No HTTP listener or CLI.
'use strict';
const path = require('node:path');
const { Worker, Journal } = require('./worker.cjs');
const { modelId, text } = require('./work.cjs');
const write = value => process.stdout.write(JSON.stringify(value) + '\n');

async function main(api) {
    let worker, store, call, last, stopped = false, sequence = 0;
    const queue = [];
    const lines = require('node:readline').createInterface({input:process.stdin,terminal:false});
    const quit = () => { stopped = true; worker?.wire.wake?.(); };
    lines.on('close', quit);
    let configure;
    const ready = new Promise(resolve => { configure = resolve; });
    lines.once('close', () => configure?.(null));
    lines.on('line', line => {
        const msg = JSON.parse(line);
        if (configure) { configure(msg); configure = null; return; }
        if (msg.type === 'quit') return quit();
        if (msg.type === 'reply' || msg.type === 'part') {
            if (!call || call.id !== msg.id) return;
            if (msg.type === 'part') { if (text(msg.value)) call.update?.(msg.value); }
            else call.finish(msg.value);
            return;
        }
        if (queue.length < 32) queue.push(msg);
        worker?.wire.wake?.();
    });
    function generate(_, prompt, signal, update) {
        return new Promise((resolve,reject) => {
            if (call || signal.aborted || !text(prompt)) return reject(new Error('Turn unavailable'));
            const id = ++sequence;
            const cancel = () => { write({type:'cancel',id}); finish(); };
            function finish(value) {
                call = null;
                signal.removeEventListener('abort',cancel);
                if (text(value) && !/<\/?think(?:ing)?>/i.test(value)) resolve(value);
                else reject(new Error('Incomplete reply'));
            }
            call = {id,update,finish};
            signal.addEventListener('abort',cancel,{once:true});
            write({type:'ask',id,prompt,live:!!update});
        });
    }
    try {
        const config = await ready;
        if (!config || stopped) return;
        const {home,model} = config;
        if (!modelId(model)) throw new Error('Model unavailable');
        const directory = path.join(home,'ninja');
        store = new Journal(path.join(home,'journal'), JSON.stringify([directory,model]), path.join(home,'keys'));
        worker = new Worker({directory,model,generate},api,store,()=>{});
        while (!stopped) {
            const command = queue.shift();
            if (command) {
                const {type,pair,code} = command;
                if (type === 'compare') await worker.sync({type,pair,model,access:'live'});
                if (type === 'confirm') await worker.sync({type,pair,code});
                if (type === 'remove') await worker.sync({type,pair});
            }
            const view = await worker.tick();
            const active = view.jobs.filter(j=>j.incoming && !j.ended);
            const state = JSON.stringify({type:'state',
                pairs:view.pairs.map(({id,peer,phase,code,online})=>({id,peer,phase,code,online})),
                busy:!!worker.current || !!worker.live, pending:active.length, warning:!!view.warning});
            if (state !== last) { process.stdout.write(state+'\n'); last = state; }
            if (!queue.length && !stopped) await worker.wire.wait(worker.live ? 100 : 500);
        }
    } finally {
        worker?.stop();
        store?.close();
        lines.close();
        process.stdin.pause();
    }
}
module.exports = {main};
