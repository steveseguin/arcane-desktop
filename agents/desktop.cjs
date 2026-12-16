// Optional desktop bridge. A fixed local Ninja profile, one action per process.
// Requests and progress use anonymous pipes. Desktop owns the UI and approvals.
'use strict';
const fs=require('node:fs'), path=require('node:path'), os=require('node:os');
const {pathToFileURL}=require('node:url');
const {interact,liveAsk,hash}=require('./work.cjs');
const {Journal}=require('./worker.cjs');

async function dispatch(api, root, directory, self, action, write, signal) {
    const session=api.readAgentSession(directory);
    if (!session?.room || session.streamId!==self) throw Error('Open the original Ninja session.');
    const room=hash(session.room);
    const profile=JSON.stringify([directory,self,room]);
    const id=hash(profile);
    const store=new Journal(path.join(root,'profiles',id),profile,path.join(root,'keys',id));
    try {
        const input={directory,self,room,action,journal:store.read().journal};
        if (action.type!=='live')
            return await interact(input,api,data=>store.save(data));
        store.close();
        return {status:await liveAsk(input,api,part=>write({part}),signal)};
    } finally { if (store.db.isOpen) store.close(); }
}

async function main() {
    const lines=require('node:readline').createInterface({input:process.stdin});
    const stop=new AbortController();
    const reader=lines[Symbol.asyncIterator]();
    const write=value=>process.stdout.write(JSON.stringify(value)+'\n');
    const {self,action}=JSON.parse((await reader.next()).value);
    if (typeof self!=='string' || !/^[A-Za-z0-9_-]{1,128}$/.test(self)) throw Error('Invalid ID');
    const home=os.homedir();
    const directory=path.join(home,'.ninja-p2p',self);
    const root=path.join(home,'Library','Application Support','Arcane','Agents');
    const packageRoot=path.join(root,'node_modules','@vdoninja','ninja-p2p','dist','agent-state.js');
    if (!fs.existsSync(packageRoot)) throw Error('Install Ninja first.');
    const api=await import(pathToFileURL(packageRoot).href);
    lines.on('close',()=>stop.abort());
    const view=await dispatch(api,root,directory,self,action,write,stop.signal);
    write({view});
    lines.close();
    process.stdin.pause();
}

module.exports={dispatch};
if (require.main===module) main().catch(()=>{ process.exitCode=1; process.stdin.pause(); });
