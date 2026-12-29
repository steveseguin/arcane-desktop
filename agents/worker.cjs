// Optional Arcane text worker. Only the owner chooses the local model and port.
// The remote interface is the existing paired job protocol, never a shell.
'use strict';
const { Work, hash, interact, modelId, text, photo, LiveWire } = require('./work.cjs');
const { randomBytes, createCipheriv, createDecipheriv } = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');

function check(ok, message) { if (!ok) throw new Error(message); }

// Parse UTF-8 SSE across arbitrary TCP boundaries. A partial answer must
// never become a successful reply, including when the engine hits its limit.
function chatStream(update) {
    let buffer = '', raw = '', answer = '', finish = false, done = false;
    function line(value) {
        if (!value.startsWith('data:')) return; // includes Arcane's prefill comments
        value = value.slice(5).trim();
        if (value === '[DONE]') { check(finish,'Missing finish reason'); done = true; return; }
        const event = JSON.parse(value);
        const choice = event.choices?.[0];
        if (!choice && event.usage) return;
        check(!finish && choice && !choice.delta?.tool_calls && !choice.delta?.function_call,'Unexpected event');
        const part = choice.delta?.content ?? '';
        check(typeof part === 'string', 'Expected text');
        raw += part;
        check(raw.length <= 16384, 'Too much output');
        if (choice.finish_reason != null) {
            check(choice.finish_reason === 'stop','Incomplete answer');
            finish = true;
        }
        const visible = raw.trim().replace(/^(?:<(think|thinking)>[\s\S]*?<\/\1>\s*)+/i,'');
        if (!finish && (/^<(think|thinking)>/i.test(visible) || /<[^>]*$/.test(visible))) return;
        if (!visible) return;
        check(!/<\/?think(?:ing)?>/i.test(visible) && text(visible) && visible.startsWith(answer),'Invalid text');
        if (visible !== answer) update(answer=visible);
    }
    return {
        push(s) {
            buffer += s;
            const lines = buffer.split(/\r?\n/);
            buffer = lines.pop();
            for (const item of lines) line(item);
        },
        end() {
            if (buffer) line(buffer);
            check(done && finish && answer,'Stream interrupted');
            return answer;
        }
    };
}

// No proxy, redirects, credentials, tools, additional context or network listener.
function local(port, route, signal, body, stream) {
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
            if (stream) response.setEncoding('utf8');
            response.on('data', chunk => {
                size += Buffer.byteLength(chunk);
                if (size > 131072) response.destroy(new Error('Response too large'));
                else if (stream) {
                    try { stream.push(chunk); } catch (e) { response.destroy(e); reject(e); }
                }
                else parts.push(chunk);
            });
            response.on('end', () => {
                try { resolve(stream ? stream.end() : JSON.parse(Buffer.concat(parts).toString('utf8'))); }
                catch { reject(new Error('Invalid local API response')); }
            });
        });
        req.on('error', reject);
        req.end(payload);
    });
}

async function generate({ port, model }, prompt, signal, update, image) {
    const models = await local(port, 'models', signal);
    check(models.data?.some(entry => entry.id === model), 'Select the configured model on the local API.');
    const content=image ? [{type:'text',text:prompt},{type:'image_url',image_url:{url:'data:image/jpeg;base64,'+image}}] : prompt;
    const response = await local(port, 'chat/completions', signal, { model, stream: !!update, max_tokens: 256,
        messages: [{ role: 'user', content }] }, update && chatStream(update));
    if (update) return response;
    const choice = response.choices?.[0];
    check(choice?.finish_reason === 'stop' && !choice.message?.tool_calls &&
        typeof choice.message?.content === 'string', 'No complete text answer.');
    const answer = choice.message.content.trim().replace(/^(?:<(think|thinking)>[\s\S]*?<\/\1>\s*)+/i, '');
    check(!/<\/?think(?:ing)?>/i.test(answer) && text(answer), 'No complete text answer within the limit.');
    return answer;
}

function taskPrompt(j) {
    if (!j.role) return j.prompt;
    if (j.role === 'reviewer')
        return 'Original request: ' + j.prompt + '\nProposed answer: ' + j.draft +
            '\nWhat should the writer improve in the proposed answer? ' +
            'Give one short suggestion about clarity, accuracy or tone. Flag unsupported claims.';
    if (j.draft)
        return 'Improve this draft using the feedback if helpful.\nDraft: ' + j.draft +
            '\nFeedback: ' + j.feedback + '\nWrite only the final answer to this request. ' +
            'Keep only the facts in the original request.\n' + j.prompt;
    return j.prompt + '\nGive just the answer. Leave out details you do not know.';
}

// Rotate across paired requesters while keeping each requester's own FIFO.
function nextPeer(items, last) {
    const peers = [...new Set(items.map(item => item.pair))].sort();
    return peers.find(id => id > last) || peers[0];
}

function runnable(j) {
    if (j.role === 'writer') return j.reviewerReady && (!j.draft || j.feedback);
    return j.role !== 'reviewer' || !!j.draft;
}

// Keep the random wrapping key out of SQLite. Windows additionally binds
// the file to the signed-in user. No key material in argv or logs.
function storageKey(folder, required) {
    fs.mkdirSync(folder,{ recursive:true, mode:0o700 });
    const file=path.join(folder,'journal.key');
    const windows=process.platform==='win32';
    function protect(bytes, method) {
        if (!windows) return bytes;
        const ps=path.join(process.env.SystemRoot,'System32','WindowsPowerShell','v1.0','powershell.exe');
        const script="$ErrorActionPreference='Stop'; Add-Type -AssemblyName System.Security; "+
            "$b=[Convert]::FromBase64String([Console]::In.ReadToEnd()); "+
            "[Console]::Write([Convert]::ToBase64String([Security.Cryptography.ProtectedData]::"+method+"($b,$null,'CurrentUser')))";
        const r=require('node:child_process').spawnSync(ps,['-NoProfile','-NonInteractive','-Command',script],
            {input:bytes.toString('base64'),windowsHide:true,timeout:10000});
        check(r.status===0,'Windows could not protect or unlock this profile. Use the original account.');
        return Buffer.from(r.stdout.toString(),'base64');
    }
    const privateToMe = stat => windows || (stat.uid===process.getuid() && !(stat.mode & 0o077));
    const dir=fs.lstatSync(folder);
    check(dir.isDirectory() && privateToMe(dir),'Choose a private key directory.');
    if (!fs.existsSync(file)) {
        check(!required,'Missing journal key. Restore the original key to resume.');
        const bytes=randomBytes(32);
        fs.writeFileSync(file,protect(bytes,'Protect'),{flag:'wx',mode:0o600,flush:true});
        return bytes;
    }
    const stat=fs.lstatSync(file);
    check(stat.isFile() && privateToMe(stat) && stat.size<=4096,'Invalid key file or permissions.');
    const bytes=protect(fs.readFileSync(file),'Unprotect');
    check(bytes.length===32,'Invalid journal key.');
    return bytes;
}

const encrypted='arcane-sealed-v1.';
class Journal {
    constructor(folder, profile, keyFolder=folder) {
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
            const previous=db.prepare('SELECT journal FROM state WHERE id=1').get().journal;
            const sealed=previous?.startsWith(encrypted);
            this.secret=storageKey(keyFolder,sealed);
            this.binding=Buffer.from(profile);
            if (sealed) this.read();
            else if (previous!=null) {
                check(JSON.parse(previous)?.pairs instanceof Array,'Invalid previous worker journal.');
                this.save(previous);
                db.exec('VACUUM');
            }
        } catch (error) { db.close(); throw error; }
    }
    read() {
        const row=this.db.prepare('SELECT journal,paused FROM state WHERE id=1').get();
        if (row.journal===null) return row;
        check(row.journal.startsWith(encrypted),'Unreadable worker journal.');
        const data=Buffer.from(row.journal.slice(encrypted.length),'base64');
        const cipher=createDecipheriv('aes-256-gcm',this.secret,data.subarray(0,12));
        cipher.setAAD(this.binding);
        cipher.setAuthTag(data.subarray(-16));
        row.journal=Buffer.concat([cipher.update(data.subarray(12,-16)),cipher.final()]).toString('utf8');
        return row;
    }
    save(journal) {
        const nonce=randomBytes(12);
        const cipher=createCipheriv('aes-256-gcm',this.secret,nonce);
        cipher.setAAD(this.binding);
        const data=Buffer.concat([nonce,cipher.update(journal,'utf8'),cipher.final(),cipher.getAuthTag()]);
        this.db.prepare('UPDATE state SET journal=? WHERE id=1').run(encrypted+data.toString('base64'));
    }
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
    close() { this.db.close(); this.secret.fill(0); }
}

class Worker {
    constructor(config, api, store, write = console.log) {
        this.config = config;
        this.store = store;
        this.api = api;
        this.wire = new LiveWire(api,config.directory);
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
        this.mailbox = null;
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
        return interact({ self, room, directory, journal, action }, api, data => store.save(data),
            Date.now(), (work, mail) => { this.mailbox={work,mail}; });
    }
    command(view, line) {
        const entered=line.trim().toUpperCase().replaceAll(' ','');
        if (/^[0-9A-F]{16}$/.test(entered)) {
            const matches=view.pairs.filter(p=>p.phase==='compare' && p.code.replaceAll(' ','')===entered);
            if (matches.length!==1) { this.write('Code mismatch. Check both screens.'); return; }
            line='confirm '+matches[0].peer+' '+entered;
        }
        // A link selects an outstanding invitation only. The owner still
        // verifies the full comparison code before granting access.
        const link=/^arcane:pair\/([a-f0-9]{12})(?:\/(live|team|both|vision))?$/.exec(line.trim());
        if (link) {
            const matches=view.pairs.filter(p=>p.phase==='invite' && p.id.startsWith(link[1]));
            if (matches.length!==1) { this.write('Invitation missing or expired. Check your room.'); return; }
            line='pair '+matches[0].peer+' '+(link[2] || '');
        }
        const [cmd, name, ...rest] = line.trim().split(/\s+/);
        const pair = view.pairs.find(p => p.peer === name);
        const job = view.jobs.find(j => !j.ended && j.incoming && j.job === name);
        if (cmd === 'stop' && name === 'live' && this.live) {
            this.live.failed=true;
            this.live.answer=null;
        } else if (cmd === 'pause' || cmd === 'resume') {
            this.store.pause(cmd === 'pause');
            this.paused = cmd === 'pause';
        } else if (cmd === 'pair' && pair?.phase === 'invite') {
            return { type: 'compare', pair: pair.id, model: this.config.model, access: rest.length ? rest.join(' ') : undefined };
        } else if (cmd === 'confirm' && pair?.phase === 'compare' && pair.model === this.config.model &&
            rest.join('').toUpperCase() === pair.code.replaceAll(' ', '')) {
            return { type: 'confirm', pair: pair.id, code: pair.code };
        } else if (cmd === 'unpair' && pair) return { type: 'remove', pair: pair.id };
        else if (cmd === 'stop' && job) return { ...job, type: 'stop' };
        else if (cmd !== 'status') this.write('Check the ID, confirmation code or command. Type status for current work.');
        this.last = '';
    }
    // An offer reserves the one local slot briefly. It contains a random,
    // single-use challenge so an old ask can never start a turn after restart.
    liveStep(view) {
        const state = this.mailbox;
        const now = Date.now();
        const pair = id => view.pairs.find(p => p.id === id && p.live && p.phase === 'paired' &&
            p.model === this.config.model && p.online);
        if (this.live && (!state || !pair(this.live.pair))) this.endLive();
        if (!state || !view.pairs.some(p => p.live)) return;
        const { work, mail } = state;
        const send = (request,type,value) => {
            const {call,challenge} = request;
            this.wire.send(work,work.pair(request.pair),{call,challenge,type,value});
        };
        const frames = this.wire.read(work,mail,true);
        // If two owners ask simultaneously, give another machine first choice.
        const first = nextPeer(frames.filter(f=>f.type==='open'),this.lastLive);
        frames.sort((a,b)=>Number(b.pair===first)-Number(a.pair===first));
        for (const frame of frames) {
            if (!pair(frame.pair)) continue;
            const turn = this.live;
            if (frame.type === 'open') {
                if (turn || this.current || this.paused) { send(frame,'busy'); continue; }
                this.live = { pair:frame.pair, call:frame.call, challenge:randomBytes(16).toString('hex'),
                    until:now+6500, last:now, controller:new AbortController() };
                send(this.live,'offer');
                continue;
            }
            if (!turn || turn.pair !== frame.pair || turn.call !== frame.call) continue;
            if (frame.type === 'cancel') { this.endLive(); continue; }
            if (frame.challenge !== turn.challenge || now >= turn.until) continue;
            if (frame.type === 'ping' && turn.started) turn.until = now+6500;
            if (frame.type !== 'ask' || turn.started) continue;
            const visual=pair(frame.pair).vision && photo(frame.value?.image);
            const prompt=visual ? frame.value.text : frame.value;
            if (!text(prompt)) continue;
            if (this.paused) { send(turn,'busy'); this.endLive(); continue; }
            turn.started = true;
            turn.until = now+6500;
            this.lastLive = turn.pair;
            const signal = AbortSignal.any([turn.controller.signal, AbortSignal.timeout(120000)]);
            void (this.config.generate || generate)(this.config, prompt, signal, value => {
                // Publish one early phrase for speech without increasing the
                // sustained packet rate. The receiver still gets full prefixes.
                if (!turn.opening && /[.?!。！？]\s|\n|^[\s\S]{11,}[:,;]\s|^[\s\S]{38,}\s/u.test(value))
                    turn.opening='ready';
                if (!turn.part || turn.opening==='ready') this.wire.wake?.();
                turn.part=value;
            },visual && frame.value.image).then(value => { turn.answer=value; }, () => { turn.failed=true; })
                .finally(()=>this.wire.wake?.());
        }
        const t = this.live;
        if (!t) return;
        if (now >= t.until || t.failed || t.answer) {
            send(t,t.answer && now<t.until ? 'done' : 'failed',t.answer);
            this.endLive();
        } else if (t.part && t.part !== t.sent && (!t.sent || t.opening==='ready' || now-t.last>=240)) {
            if (t.opening==='ready') t.opening='sent';
            send(t,'part',t.sent=t.part);
            t.last=now;
        } else if (now-t.last>=1500) {
            send(t,'ping');
            t.last=now;
        }
    }
    endLive() {
        this.live?.controller.abort();
        this.live=null;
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
                if (job) view = await this.sync({ ...job, type: current.answer ? current.output : 'fail', text: current.answer });
                current.controller.abort();
                this.current = null;
            }
        }
        // Losing transport must not prevent a previously accepted local job.
        try { this.liveStep(view); }
        catch {
            this.endLive();
            this.write('Live connection interrupted. Check Ninja before asking again.');
        }
        if (!this.paused) {
            // One fresh admission per tick. Leave further requests awaiting review.
            const queue = view.jobs.filter(allowed).reverse();
            const pending = queue.filter(j => j.status === 'review');
            const next = nextPeer(pending,this.lastAdmitted);
            const waiting = pending.find(j=>j.pair===next);
            if (waiting && queue.filter(j => j.status !== 'review').length < 4) {
                view = await this.sync({ ...waiting, type: 'accept' });
                this.lastAdmitted = waiting.pair;
            }
            if (!this.current && !this.live) {
                let job = view.jobs.find(j => allowed(j) && runnable(j) && j.status === 'running');
                if (!job) {
                    const next = view.jobs.filter(allowed).reverse().find(j => runnable(j) && j.status === 'accepted');
                    if (next) {
                        view = await this.sync({ ...next, type: 'start' });
                        job = view.jobs.find(j => j.digest === next.digest && allowed(j) && j.status === 'running');
                    }
                }
                if (job) this.start(job);
            }
        }
        const status = [this.paused ? 'Paused' : 'Ready',
            this.live && 'Live · ' + view.pairs.find(p => p.id === this.live.pair)?.peer + ' · stop live',
            ...view.pairs.map(p => p.peer + ' ' + p.phase +
            (p.phase === 'compare' ? ' ' + p.code + '\nCheck both screens privately. Enter the matching code here to allow automatic replies for 30 days.' : '') +
            (p.team ? '\nAllows drafts and feedback with a second worker selected by ' + p.peer + '.' : '') +
            (p.vision ? '\nAllows live chat and one photo per question.' : p.live ? '\nAllows live text streaming.' : '')),
            ...view.jobs.map(j => j.job + ' ' + j.peer + ' ' + j.status +
                (j.role ? ' · ' + j.role + ' with ' + j.partner : '')), view.warning].filter(Boolean).join('\n');
        if (status !== this.last) { this.last = status; this.write(status); }
        return view;
    }
    start(job) {
        const task = this.current = { id: job.digest, controller: new AbortController(),
            output: job.role === 'writer' && !job.draft ? 'draft' : 'finish' };
        const run = async () => {
            try {
                const runId = job.role ? job.digest + '/' + task.output : job.digest;
                const remaining = this.store.begin({ digest: runId, deadline: job.deadline });
                const signal = AbortSignal.any([task.controller.signal, AbortSignal.timeout(remaining)]);
                const answer = await (this.config.generate || generate)(this.config, taskPrompt(job), signal);
                if (!signal.aborted) task.answer = answer;
            } catch { if (!task.controller.signal.aborted) this.write('No complete reply. Check the local model, port and time limit.'); }
            finally { task.done = true; }
        };
        void run();
    }
    stop() { this.current?.controller.abort(); this.endLive(); this.wire.close(); }
}

async function main(args) {
    const { values } = require('node:util').parseArgs({ args, options: {
        'state-dir': { type: 'string' }, 'data-dir': { type: 'string' }, 'key-dir': {type:'string'},
        port: { type: 'string', default: '8123' }, paths: { type: 'boolean' },
        model: { type: 'string' }, help: { type: 'boolean' } } });
    if (values.help) {
        console.log('node worker.cjs --state-dir <dedicated Ninja folder> --model <local model ID> [--port 8123] [--data-dir <private folder>] [--key-dir <private folder>]');
        console.log('Use --paths with the same folder options to locate backups without opening or upgrading a journal.');
        return;
    }
    const model = values.model, port = Number(values.port);
    check(values['state-dir'] && (values.paths || (modelId(model) && Number.isInteger(port) && port > 0 && port <= 65535)),
        'Choose a sidecar folder, exact model ID and local port. Use --help for an example.');
    const directory = fs.realpathSync(values['state-dir']);
    const folder = path.resolve(values['data-dir'] || path.join(process.env.LOCALAPPDATA || require('node:os').homedir(),
        'Arcane Worker', hash(directory).slice(0, 24)));
    check(!folder.startsWith(directory + path.sep) && folder !== directory, 'Keep the journal separate from Ninja.');
    const keys=path.resolve(values['key-dir'] || path.join(require('node:os').homedir(),'.arcane-worker-keys',hash(folder)));
    check(keys!==directory && !keys.startsWith(directory+path.sep) && keys!==folder && !keys.startsWith(folder+path.sep),
        'Keep the key directory separate from the journal and Ninja.');
    if (values.paths) {
        console.log('Worker data folder  ' + folder);
        console.log('Key folder          ' + keys);
        console.log('Back up both privately while the worker is stopped. The key is created on first use with 0.11.');
        return;
    }
    const api = await import('@vdoninja/ninja-p2p/agent-state');
    const store = new Journal(folder, JSON.stringify([directory, model, port]),keys);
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
        console.log('Paste an Arcane invite | pair ID [team|live|both|vision] | confirm ID CODE | pause | resume | stop JOB | unpair ID | quit');
        try {
            while (!done) {
                await worker.tick(commands.shift());
                if (!commands.length) await worker.wire.wait(worker.live ? 100 : 500);
            }
        } finally { worker.stop(); }
    } finally { lines.close(); process.stdin.pause(); store.close(); }
}

module.exports = { Worker, Journal, generate, chatStream };
if (require.main === module) main(process.argv.slice(2)).catch(error => {
    console.error('Arcane worker stopped. ' + error.message);
    process.exitCode = 1;
});
