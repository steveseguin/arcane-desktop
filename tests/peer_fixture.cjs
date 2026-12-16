// Private loopback relay and requester for peer_handoff.py. Runs on Windows or WSL.
const {spawn} = require("node:child_process");
const {once} = require("node:events");
const path = require("node:path");
const readline = require("node:readline");
const ninja = path.resolve(process.env.ARCANE_TEST_NINJA || "build/ninja-check/node_modules/@vdoninja/ninja-p2p");
const {startRelayServer} = require(path.join(ninja, "runtime/relay-server.cjs"));

async function run() {
  const input = readline.createInterface({input: process.stdin});
  const lines = input[Symbol.asyncIterator]();
  const {room, token, key, state} = JSON.parse((await lines.next()).value);
  const relay = await startRelayServer({host: "127.0.0.1", port: 0, token});
  let desk;
  try {
    const env = {NINJA_RELAY_URL: "http://127.0.0.1:" + relay.port,
                 NINJA_RELAY_KEY: key, NINJA_RELAY_TOKEN: token};
    for (const name of ["SystemRoot", "TEMP", "TMP", "PATH"]) {
      if (process.env[name]) env[name] = process.env[name];
    }
    const connect = () => spawn(process.execPath, [path.join(ninja, "dist/cli.js"), "agent", "--id", "desk",
                 "--state-dir", state, "--transport", "http", "--room", room],
                 {env, windowsHide: true, stdio: ["ignore", "ignore", "inherit"]});
    desk = connect();
    await once(desk, "spawn");
    console.log(relay.port, desk.pid);
    // Keep the requester alive until the harness disconnects it.
    const timer = setTimeout(() => input.close(), 150000);
    while ((await lines.next()).value === "offline") {
      if (desk.kill()) await once(desk,"exit");
      console.log("offline");
      if ((await lines.next()).value === "online") {
        desk = connect();
        await once(desk, "spawn");
        console.log(desk.pid);
      } else break;
    }
    clearTimeout(timer);
  } finally {
    if (desk && desk.exitCode === null && desk.kill()) await once(desk, "exit");
    await relay.close();
    input.close();
    process.stdin.pause();
  }
}
run().catch(error => { console.error(error.message); process.exitCode = 1; });
