// Optional data-only rehearsal. No hosted signaling, accounts, tools or inference.
const assert = require("node:assert/strict");
const {randomUUID} = require("node:crypto");
const {once} = require("node:events");
const {createRequire} = require("node:module");
const fs = require("node:fs");
const os = require("node:os");
const {pathToFileURL} = require("node:url");
const path = require("node:path");
const {setTimeout: delay} = require("node:timers/promises");
const base = path.resolve(__dirname, "../build/ninja-check");
const packages = createRequire(path.join(base, "package.json"));
const SDK = packages("@vdoninja/sdk/node");
const {P2pMcpServer} = packages("@vdoninja/mcp/scripts/vdo-mcp-p2p.js");
const {WebSocketServer} = packages("ws");

// Only discovery and WebRTC negotiation pass through this test server.
async function signaling() {
  const server = new WebSocketServer({host: "127.0.0.1", port: 0, path: "/" + randomUUID()});
  const sockets = new Map(), publishers = new Map();
  server.on("connection", socket => {
    const id = randomUUID();
    sockets.set(id, socket);
    socket.on("close", () => {
      sockets.delete(id);
      for (const [key, value] of publishers) if (value === socket) publishers.delete(key);
    });
    socket.on("message", bytes => {
      const msg = JSON.parse(bytes);
      assert.equal(msg.pipe, undefined, "application messages must use WebRTC");
      if (msg.request === "joinroom") {
        socket.send(JSON.stringify({request: "listing", list: [], id}));
      } else if (msg.request === "seed") {
        publishers.set(msg.streamID, socket);
      } else if (msg.request === "play") {
        publishers.get(msg.streamID).send(JSON.stringify({...msg, UUID: id}));
      } else if (msg.description || msg.candidates || msg.candidate) {
        sockets.get(msg.UUID)?.send(JSON.stringify({...msg, UUID: id}));
      }
    });
  });
  await once(server, "listening");
  return {server, host: "ws://127.0.0.1:" + server.address().port + server.options.path};
}

async function until(check, label) {
  for (let i = 0; i < 500; i++) {
    if (check()) return;
    await delay(20);
  }
  throw new Error("Timed out waiting for " + label);
}

async function run() {
  const entry = path.join(path.dirname(packages.resolve("@vdoninja/ninja-p2p/package.json")), "dist/index.js");
  const ninja = await import(pathToFileURL(entry).href);
  const {server, host} = await signaling();
  const temp = fs.realpathSync(os.tmpdir());
  const work = fs.mkdtempSync(path.join(temp, "arcane-team-"));
  const room = ninja.generateRoomName(), password = randomUUID(), participants = [];
  const project = randomUUID();
  async function peer(name) {
    const sdk = new SDK({host, password, stunServers: [], turnServers: false, autoRelay: false});
    const identity = {streamId: name, name, instanceId: ninja.createInstanceId(), role: "fixture"};
    const links = new Set(), received = new Set();
    const stateDir = path.join(work, identity.instanceId);
    ninja.writeAgentSession(stateDir, {room, streamId: name});
    const inbox = new P2pMcpServer({stateDir, readOnly: true});
    const node = {name, sdk, identity, links, received, inbox};
    participants.push(node);
    sdk.addEventListener("dataChannelOpen", ({detail}) => links.add(detail.uuid));
    sdk.addEventListener("dataReceived", ({detail}) => {
      const e = ninja.parseEnvelope(detail.data);
      if (!e || e.to !== name || e.type !== "event" || e.payload?.project !== project) return;
      const sender = participants.find(p => p.id === detail.uuid);
      assert.equal(e.from.instanceId, sender.identity.instanceId);
      assert.equal(e.from.streamId, sender.name);
      assert(!detail.fallback);
      if (received.has(e.id)) return;
      assert(ninja.isInboxWorthy(e.type));
      ninja.storeInboxMessage(stateDir, e);
      received.add(e.id);
    });
    await sdk.connect();
    await sdk.joinRoom({room, password});
    node.id = sdk.state.uuid;
    assert(node.id);
    await sdk.announce({streamID: name});
    return node;
  }

  async function link(left, right) {
    await left.sdk.view(right.name, {audio: false, video: false});
    await until(() => left.links.has(right.id) && right.links.has(left.id), "bidirectional channel");
  }

  async function send(from, to, kind, data) {
    const event = ninja.createEnvelope(from.identity, "event", {project, kind, data}, {to: to.name});
    assert(from.sdk.sendData(ninja.envelopeToWire(event), to.id));
    await until(() => to.received.has(event.id), kind);
    // Each scripted role reads its own inbox through Ninja MCP's tool implementation.
    const {messages, consumed} = await to.inbox.callTool("p2p_read", {});
    assert.equal(consumed, false);
    const {envelope} = messages.find(m => m.envelope.id === event.id);
    assert.equal(envelope.payload.kind, kind);
    return envelope.payload.data;
  }

  function report(worker, result) {
    worker.sdk.onRequest("arcane.project.status", (query, uuid) => {
      // The fixture knows its three endpoints. Real workers need durable device grants.
      const caller = participants.find(p => p.id === uuid);
      if (caller?.name !== "desk" || query?.project !== project) return {available: false};
      return {available: true, result};
    });
  }

  try {
    const desk = await peer("desk"), writer = await peer("writer"), reviewer = await peer("reviewer");
    await link(desk, writer);
    await link(desk, reviewer);
    await link(writer, reviewer);
    const [write, review] = await Promise.all([
      send(desk, writer, "assignment", {title: "Game night", day: "Friday"}),
      send(desk, reviewer, "assignment", {expectedDay: "Friday"})
    ]);
    assert.equal(writer.received.size, 1);
    assert.equal(reviewer.received.size, 1);
    console.log("PASS one controller without a model sent two assignments read via Ninja MCP");

    await desk.sdk.disconnect();
    const draft = write.title + " on " + write.day;
    const received = await send(writer, reviewer, "draft", draft);
    const approved = received.endsWith(review.expectedDay);
    const answer = await send(reviewer, writer, "review", {approved});
    assert.equal(answer.approved, true);
    report(writer, draft);
    report(reviewer, approved);
    assert.equal(desk.received.size, 0);
    console.log("PASS direct worker discussion while the controller was disconnected");

    const back = await peer("desk");
    assert.notEqual(back.id, desk.id);
    await link(back, writer);
    await link(back, reviewer);
    // The workers supply their own state. The new connection has no replay history.
    const status = (worker, id) => back.sdk.request("arcane.project.status", {project: id}, worker.id);
    const [page, verdict] = await Promise.all([status(writer, project), status(reviewer, project)]);
    assert.equal(page.result, "Game night on Friday");
    assert.equal(verdict.result, true);
    assert.equal((await status(writer, randomUUID())).available, false);
    console.log("PASS a fresh controller received both results over WebRTC");
  } finally {
    await Promise.all(participants.map(p => p.sdk.disconnect()));
    server.close();
    assert.equal(path.dirname(fs.realpathSync(work)), temp);
    assert.equal(fs.realpathSync(work), work);
    fs.rmSync(work, {recursive: true});
  }
}

setTimeout(() => { console.error("WebRTC test timed out"); process.exit(1); }, 45000).unref();
run().then(() => process.exit(0), e => { console.error(e); process.exit(1); });
