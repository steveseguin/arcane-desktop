// Two isolated WPF profiles and two real Ninja processes, no public room.
const {randomBytes}=require("node:crypto");
const {spawn}=require("node:child_process");
const {once}=require("node:events");
const path=require("node:path");
const root=path.resolve(__dirname,"..");
const {startRelayServer}=require(path.join(root,"build/Connections/tools-1/node_modules/@vdoninja/ninja-p2p/runtime/relay-server.cjs"));

async function test() {
    const secret=()=>randomBytes(32).toString("hex");
    const token=secret();
    const relay=await startRelayServer({host:"127.0.0.1",port:0,token});
    try {
        const env={...process.env,ARCANE_LOCAL_PORT:String(relay.port),ARCANE_LOCAL_KEY:secret(),ARCANE_LOCAL_TOKEN:token};
        const args=process.argv.length>2 ? ["--host",...process.argv.slice(2)] : ["--quick-pair"];
        const child=spawn(path.join(root,"build/Smoke.exe"),args,
            {cwd:root,env,stdio:"inherit",windowsHide:true,timeout:125000});
        const [code]=await once(child,"exit");
        if (code!==0) throw Error("Desktop test failed");
    } finally { await relay.close(); }
}
test().catch(error=>{console.error(error.message);process.exitCode=1;});
