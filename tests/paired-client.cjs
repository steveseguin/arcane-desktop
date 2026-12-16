// Exercise the Mac helper, encrypted migration and a photo turn without a Mac or camera.
'use strict';
const assert=require('node:assert/strict'), fs=require('node:fs'), os=require('node:os');
const path=require('node:path'), http=require('node:http');
const {setTimeout:wait}=require('node:timers/promises');
const {Worker,Journal}=require('../agents/worker.cjs');
const {dispatch}=require('../agents/desktop.cjs');
const {photo}=require('../agents/work.cjs');
async function main(folder) {
    const dist=path.join(folder,'Library','Application Support','Arcane','Agents','node_modules','@vdoninja','ninja-p2p','dist');
    fs.mkdirSync(dist,{recursive:true});
    fs.writeFileSync(path.join(dist,'agent-state.js'),`
        exports.readAgentSession=()=>({streamId:"mac",room:"fixture",connected:true,updatedAt:Date.now()});
        exports.readPeersSnapshot=()=>[];
        exports.listInboxMessages=()=>[];
    `);
    const bridge=require('node:child_process').spawnSync(process.execPath,[require.resolve('../agents/desktop.cjs')],{
        env:{...process.env,HOME:folder,USERPROFILE:folder},encoding:'utf8',timeout:20000,
        input:JSON.stringify({self:'mac',action:{type:'refresh'}})+'\n'
    });
    assert.equal(bridge.status,0,bridge.error?.message || bridge.stderr);
    assert.deepEqual(JSON.parse(bridge.stdout).view.pairs,[]);
    console.log('PASS Mac helper startup, module discovery and response over stdio');
    const dbPath=path.join(folder,'original'), keys=path.join(folder,'keys');
    const secret=JSON.stringify({pairs:[],jobs:[{question:'test-only-private-entry'}]});
    let db=new Journal(dbPath,'owner',keys);
    db.db.prepare('UPDATE state SET journal=?').run(secret);
    db.close();
    db=new Journal(dbPath,'owner',keys);
    assert.equal(db.read().journal,secret);
    db.close();
    const file=path.join(dbPath,'worker.sqlite');
    assert(!fs.readFileSync(file).includes('test-only-private-entry'));
    const key=path.join(keys,'journal.key');
    fs.renameSync(key,key+'.backup');
    assert.throws(()=>new Journal(dbPath,'owner',keys),/Missing journal key/);
    assert(!fs.existsSync(key));
    fs.renameSync(key+'.backup',key);
    db=new Journal(dbPath,'owner',keys);
    assert.equal(db.read().journal,secret);
    db.db.exec("UPDATE state SET journal=substr(journal,1,22)||'AAAA'||substr(journal,27)");
    assert.throws(()=>db.read());
    db.close();
    console.log('PASS plaintext migration, key recovery and tamper rejection');
    const mail={mac:[],studio:[]}, calls=[];
    const api={
        readAgentSession:streamId=>({streamId,room:'testing',connected:true,updatedAt:Date.now()}),
        readPeersSnapshot:()=>Object.keys(mail).map(streamId=>({streamId,connected:true,skills:['handoff-v1']})),
        listInboxMessages:who=>mail[who],
        queueAgentAction(from,payload) {
            mail[payload.target].push({envelope:{type:'handoff',to:payload.target,from:{streamId:from},payload}});
            return {id:'delivery'};
        }
    };
    const server=http.createServer(async(req,res)=>{
        if (req.url==='/v1/models') return res.end(JSON.stringify({data:[{id:'test'}]}));
        let raw='';
        for await (const part of req) raw+=part;
        calls.push(JSON.parse(raw).messages[0].content);
        res.end('data: {"choices":[{"delta":{"content":"Example"},"finish_reason":"stop"}]}\n\ndata: [DONE]\n\n');
    });
    await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));
    const store=new Journal(path.join(folder,'studio'),'profile');
    const worker=new Worker({directory:'studio',model:'test',port:server.address().port},api,store,()=>{});
    const parts=[];
    const run=action=>dispatch(api,folder,'mac','mac',action,msg=>parts.push(msg.part),AbortSignal.timeout(10000));
    const refresh=()=>run({type:'refresh'});
    let polling=true;
    try {
        const {id}= (await run({type:'invite',peer:'studio'})).pairs[0];
        await worker.tick('arcane:pair/'+id.slice(0,12)+'/vision');
        const pair=(await refresh()).pairs[0];
        assert(pair.vision && pair.live && !pair.team);
        assert.equal(pair.phase,'compare');
        await run({type:'confirm',pair:id,code:pair.code});
        await worker.tick('0000 0000 0000 0000');
        assert.notEqual((await refresh()).pairs[0].phase,'paired');
        await worker.tick(pair.code);
        assert.equal((await refresh()).pairs[0].phase,'paired');
        const image=Buffer.from([255,216,255,224,0,1,255,217]).toString('base64');
        assert(photo(image) && !photo('https://invalid') && !photo(image.repeat(3000)));
        const tick=(async()=>{while(polling){await worker.tick();await wait(20);}})();
        try {
            const live={type:'live',pair:id,text:'Describe this picture.',image};
            await assert.rejects(run({...live,image:'file:///tmp/test'}));
            assert.equal((await run(live)).status,'done');
            assert.equal(calls.length,1);
            assert.equal(calls[0][1].image_url.url,'data:image/jpeg;base64,'+image);
            assert.deepEqual(parts,['Example']);
            assert(!JSON.stringify(mail).includes(image) && !store.read().journal.includes(image));
            assert.equal((await refresh()).jobs.length,0);
        } finally { polling=false; await tick; }
        console.log('PASS Mac bridge, short invite, two approvals and private photo stream with fixture model');
    } finally {worker.stop();store.close();server.closeAllConnections();server.close();}
}
const dir=fs.mkdtempSync(path.join(os.tmpdir(),'arcane-pair-'));
main(dir).finally(()=>fs.rmSync(dir,{recursive:true,force:true})).catch(e=>{console.error(e);process.exitCode=1;});
