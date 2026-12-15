// Optional Arcane text worker. Only the owner chooses the local model and port.
// The remote interface is the existing paired job protocol, never a shell.
'use strict';
const { Work, hash, interact, modelId, text } = require('./work.cjs');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');

function check(ok, message) { if (!ok) throw new Error(message); }

// No proxy, redirects, credentials, tools, additional context or network listener.
function local(port, route, signal, body) {
    return new Promise((resolve, reject) => {
        const payload = body ? Buffer.from(JSON.stringify(body)) : null;
        const req = http.request({ hostname: '127.0.0.1', port, path: '/v1/' + route, signal,
            method: payload ? 'POST' : 'GET', headers: payload ?
                { 'Content-Type': 'application/json', 'Content-Length': payload.length } : {} }, response => {
            const parts = [];
            let size = 0;
            response.on('error', reject);
            if (response.statusCode !== 200) {
                response.destroy();
                reject(new Error('Local API returned HTTP ' + response.statusCode));
                return;
            }
            response.on('data', chunk => {
                size += chunk.length;
                if (size > 131072) response.destroy(new Error('Response too large'));
                else parts.push(chunk);
            });
            response.on('end', () => {
                try { resolve(JSON.parse(Buffer.concat(parts).toString('utf8'))); }
                catch { reject(new Error('Invalid local API response')); }
            });
        });
        req.on('error', reject);
        req.end(payload);
    });
}

async function generate({ port, model }, prompt, signal) {
    const models = await local(port, 'models', signal);
    check(models.data?.some(entry => entry.id === model), 'Select the configured model on the local API.');
    const response = await local(port, 'chat/completions', signal, { model, stream: false, max_tokens: 256,
        messages: [{ role: 'user', content: prompt }] });
    const choice = response.choices?.[0];
    check(choice?.finish_reason === 'stop' && !choice.message?.tool_calls &&
        typeof choice.message?.content === 'string', 'No complete text answer.');
    const answer = choice.message.content.trim().replace(/^(?:<(think|thinking)>[\s\S]*?<\/\1>\s*)+/i, '');
    check(!/<\/?think(?:ing)?>/i.test(answer) && text(answer), 'No complete text answer within the limit.');
    return answer;
}

class Journal {
    constructor(folder, profile) {
        const { DatabaseSync } = require('node:sqlite');
        fs.mkdirSync(folder, { recursive: true, mode: 0o700 });
        const stat = fs.lstatSync(folder);
        check(stat.isDirectory() && (process.platform === 'win32' ||
            (stat.uid === process.getuid() && !(stat.mode & 0o077))), 'Choose a private data directory.');
        const file = path.join(folder, 'worker.sqlite');
        if (fs.existsSync(file)) check(fs.lstatSync(file).isFile(), 'Invalid journal path.');
        const db = this.db = new DatabaseSync(file);
        try {
            db.exec('PRAGMA locking_mode=EXCLUSIVE; PRAGMA synchronous=FULL; PRAGMA secure_delete=ON;' +
                'BEGIN EXCLUSIVE; CREATE TABLE IF NOT EXISTS state (id INTEGER PRIMARY KEY, profile TEXT, journal TEXT, paused INTEGER);' +
                'CREATE TABLE IF NOT EXISTS runs (id TEXT PRIMARY KEY, until_ms INTEGER, attempts INTEGER); COMMIT;');
            db.prepare('INSERT OR IGNORE INTO state VALUES(1,?,NULL,0)').run(profile);
            check(db.prepare('SELECT profile FROM state').get().profile === profile,
                'This journal belongs to a different sidecar, port or model. Use the original configuration.');
        } catch (error) { db.close(); throw error; }
    }
    read() { return this.db.prepare('SELECT journal,paused FROM state WHERE id=1').get(); }
    save(journal) { this.db.prepare('UPDATE state SET journal=? WHERE id=1').run(journal); }
    pause(yes) { this.db.prepare('UPDATE state SET paused=? WHERE id=1').run(yes ? 1 : 0); }
    begin(job) {
        // Allow one recovery of interrupted local inference, within the original clock.
        const now = Date.now();
        this.db.prepare('DELETE FROM runs WHERE until_ms < ?').run(now - 86400000);
        const run = this.db.prepare('INSERT INTO runs VALUES(?,?,1) ON CONFLICT(id) DO UPDATE SET attempts=attempts+1 RETURNING *')
            .get(job.digest, Math.min(now + 120000, job.deadline));
        check(run.attempts <= 2 && run.until_ms > now, 'Job time or attempt limit reached.');
        return run.until_ms - now;
    }
    close() { this.db.close(); }
}

class Worker {
    constructor(config, api, store, write = console.log) {
        this.config = config;
        this.store = store;
        this.api = api;
        this.write = write;
        const { directory } = config;
        const session = api.readAgentSession(directory);
        const saved = JSON.parse(store.read().journal);
        this.self = saved?.self ?? session?.streamId;
        this.room = saved?.room ?? (session?.room && hash(session.room));
        check(this.room && this.self, 'Start the dedicated Ninja sidecar first.');
        this.paused = !!store.read().paused;
    }
    async sync(action = { type: 'refresh' }) {
        const { self, room, api, store, config: { directory } } = this;
        const { journal } = store.read();
        const session = api.readAgentSession(directory);
        if (!session && journal) {
            // With no sidecar, only local actions are possible. Keep the outbox.
            const work = new Work(JSON.parse(journal), self, room);
            work.expire();
            work.act(action);
            const next = JSON.stringify(work.db);
            if (next !== journal) store.save(next);
            return { ...work.view([]), applied: true };
        }
        check(session?.streamId === self && hash(session.room) === room, 'Ninja identity changed. Restore the original session.');
        return interact({ self, room, directory, journal, action }, api, data => store.save(data));
    }
    command(view, line) {
        const [cmd, name, ...rest] = line.trim().split(/\s+/);
        const pair = view.pairs.find(p => p.peer === name);
        const job = view.jobs.find(j => !j.ended && j.incoming && j.job === name);
        if (cmd === 'pause' || cmd === 'resume') {
            this.store.pause(cmd === 'pause');
            this.paused = cmd === 'pause';
        } else if (cmd === 'pair' && pair?.phase === 'invite') {
            return { type: 'compare', pair: pair.id, model: this.config.model };
        } else if (cmd === 'confirm' && pair?.phase === 'compare' && pair.model === this.config.model &&
            rest.join('').toUpperCase() === pair.code.replaceAll(' ', '')) {
            return { type: 'confirm', pair: pair.id, code: pair.code };
        } else if (cmd === 'unpair' && pair) return { type: 'remove', pair: pair.id };
        else if (cmd === 'stop' && job) return { ...job, type: 'stop' };
        else if (cmd !== 'status') this.write('Check the ID, confirmation code or command. Type status for current work.');
        this.last = '';
    }
    async tick(line) {
        let view = await this.sync();
        if (line) {
            const action = this.command(view, line);
            if (action) view = await this.sync(action);
        }
        const allowed = j => j.incoming && !j.ended && view.pairs.some(p =>
            p.id === j.pair && p.phase === 'paired' && p.model === this.config.model);
        const current = this.current;
        if (current) {
            const job = view.jobs.find(j => j.digest === current.id && allowed(j) && j.status === 'running');
            if (!job || current.done) {
                if (job) view = await this.sync({ ...job, type: current.answer ? 'finish' : 'fail', text: current.answer });
                current.controller.abort();
                this.current = null;
            }
        }
        if (!this.paused) {
            // One fresh admission per tick. Leave further requests awaiting review.
            const queue = view.jobs.filter(allowed).reverse();
            const waiting = queue.find(j => j.status === 'review');
            if (waiting && queue.filter(j => j.status !== 'review').length < 4)
                view = await this.sync({ ...waiting, type: 'accept' });
            if (!this.current) {
                let job = view.jobs.find(j => allowed(j) && j.status === 'running');
                if (!job) {
                    const next = view.jobs.filter(allowed).reverse().find(j => j.status === 'accepted');
                    if (next) {
                        view = await this.sync({ ...next, type: 'start' });
                        job = view.jobs.find(j => j.digest === next.digest && allowed(j) && j.status === 'running');
                    }
                }
                if (job) this.start(job);
            }
        }
        const status = [this.paused ? 'Paused' : 'Ready', ...view.pairs.map(p => p.peer + ' ' + p.phase +
            (p.phase === 'compare' ? ' ' + p.code + '\nCompare all groups privately. Confirm grants automatic text answers for 30 days.' : '')),
            ...view.jobs.map(j => j.job + ' ' + j.peer + ' ' + j.status), view.warning].filter(Boolean).join('\n');
        if (status !== this.last) { this.last = status; this.write(status); }
    }
    start(job) {
        const task = this.current = { id: job.digest, controller: new AbortController() };
        const run = async () => {
            try {
                const signal = AbortSignal.any([task.controller.signal, AbortSignal.timeout(this.store.begin(job))]);
                const answer = await generate(this.config, job.prompt, signal);
                if (!signal.aborted) task.answer = answer;
            } catch { if (!task.controller.signal.aborted) this.write('No complete reply. Check the local model, port and time limit.'); }
            finally { task.done = true; }
        };
        void run();
    }
    stop() { this.current?.controller.abort(); }
}

async function main(args) {
    const { values } = require('node:util').parseArgs({ args, options: {
        'state-dir': { type: 'string' }, 'data-dir': { type: 'string' }, port: { type: 'string', default: '8123' },
        model: { type: 'string' }, help: { type: 'boolean' } } });
    if (values.help) {
        console.log('node worker.cjs --state-dir <dedicated Ninja folder> --model <local model ID> [--port 8123] [--data-dir <private folder>]');
        return;
    }
    const model = values.model, port = Number(values.port);
    check(values['state-dir'] && modelId(model) && Number.isInteger(port) && port > 0 && port <= 65535,
        'Choose a sidecar folder, exact model ID and local port. Use --help for an example.');
    const directory = fs.realpathSync(values['state-dir']);
    const api = await import('@vdoninja/ninja-p2p/agent-state');
    const folder = path.resolve(values['data-dir'] || path.join(process.env.LOCALAPPDATA || require('node:os').homedir(),
        'Arcane Worker', hash(directory).slice(0, 24)));
    check(!folder.startsWith(directory + path.sep) && folder !== directory, 'Keep the journal separate from Ninja.');
    const store = new Journal(folder, JSON.stringify([directory, model, port]));
    const lines = require('node:readline').createInterface({ input: process.stdin, terminal: false });
    const commands = [];
    let done = false;
    const quit = () => { done = true; };
    lines.on('line', line => { if (line.trim() === 'quit') quit(); else if (commands.length < 32) commands.push(line); });
    process.on('SIGINT', quit);
    process.on('SIGTERM', quit);
    try {
        const worker = new Worker({ directory, port, model }, api, store);
        console.log('Arcane text worker · ' + worker.self + ' · ' + model + ' · 127.0.0.1:' + port);
        console.log('status | pair ID | confirm ID CODE | pause | resume | stop JOB | unpair ID | quit');
        try {
            while (!done) {
                await worker.tick(commands.shift());
                if (!commands.length) await new Promise(resolve => setTimeout(resolve, 750));
            }
        } finally { worker.stop(); }
    } finally { lines.close(); process.stdin.pause(); store.close(); }
}

module.exports = { Worker, Journal, generate };
if (require.main === module) main(process.argv.slice(2)).catch(error => {
    console.error('Arcane worker stopped. ' + error.message);
    process.exitCode = 1;
});
