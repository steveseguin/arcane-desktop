// Use SSNapp's own event buffer and MCP adapter with an isolated, populated feed.
const http = require("node:http");
const path = require("node:path");
const assert = require("node:assert/strict");
const {spawn} = require("node:child_process");
const root = path.resolve(process.argv[2] || "../ssn_app", "resources");
const {SourceObservationService} = require(path.join(root, "source-observation-service.js"));
const feed = new SourceObservationService();
function post(chatmessage) {
  feed.recordCapture({chatmessage,chatname:"Test viewer",type:"demo"}, {sourceId:"example"});
}
for (let i = 1; i <= 27; ++i) post("Earlier message "+i);
post("Where can I download the app?");
let delivered = false;
const api = http.createServer(async (req,res) => {
  res.setHeader("Content-Type","application/json");
  const send = payload=>res.end(JSON.stringify({ok:true,instanceId:"test",payload}));
  if (req.url==="/api/v1/capabilities") return send({commands:{getRecentSourceEvents:{},waitForSourceEvents:{}}});
  assert.equal(req.url,"/api/v1/command");
  let raw="";
  for await (const chunk of req) raw+=chunk;
  const {action,value} = JSON.parse(raw);
  if (action==="getRecentSourceEvents") return send(feed.eventsResult(value));
  assert.equal(action,"waitForSourceEvents");
  if (!delivered) {
    delivered=true;
    setTimeout(()=>{
      post("Thanks!");
      post("Can you show the camera again?");
      post("Is that free?");
    },100);
  }
  send(await feed.waitForEvents(value));
});
api.listen(0,"127.0.0.1",()=>{
  const child=spawn(path.resolve("build/Smoke.exe"),["--social-feed",process.execPath,
    path.join(root,"ssapp-mcp.js"),"http://127.0.0.1:"+api.address().port], {stdio:"inherit",windowsHide:true});
  const timer=setTimeout(()=>child.kill(),30000);
  child.on("exit",code=>{
    clearTimeout(timer);
    process.exitCode=code??1;
    feed.close();
    api.close();
    api.closeAllConnections();
  });
});
