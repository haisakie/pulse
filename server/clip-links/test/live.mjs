// Run after a deploy, against the real server: share a 60 MB clip the way Pulse does, check its page has Discord's
// player tags, watch it whole and in ranges (same bytes back), then delete it. Proves the free plan's limits hold
// for a full-size clip, not just the small ones in test.mjs.
//   node test/live.mjs https://pulse-clips.<sub>.workers.dev t.mp4
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { randomBytes, createHash } from "node:crypto";

const [server, file] = process.argv.slice(2);
const real = readFileSync(file);
const size = 60_000_000;
const mp4 = Buffer.concat([real, randomBytes(size - real.length)]);
const sha = b => createHash("sha256").update(b).digest("hex");
const t0 = Date.now();
const secs = () => ((Date.now() - t0) / 1000).toFixed(1) + " s";
const auth = t => ({ Authorization: `Bearer ${t}` });

async function go(path, init = {}, tries = 3) {
  for (let i = 1; ; i++) {
    const r = await fetch(server + path, init);
    if (r.status < 500 || i >= tries) return r;
    console.log(`  ${init.method || "GET"} ${path}: ${r.status} ${await r.text()}, again`);
    await new Promise(ok => setTimeout(ok, 2000 * i));
  }
}

let r = await go("/api/clips", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ size, title: "Live check", game: "Pulse", width: 1920, height: 1080, seconds: 30 }) });
const startText = await r.text();
assert.equal(r.status, 200, startText);
const s = JSON.parse(startText);
console.log(`started ${s.id} (${s.url}), parts of ${s.partSize} bytes`);
try {
  for (let i = 0, n = 1; i < size; i += s.partSize, n++) {
    const part = mp4.subarray(i, Math.min(i + s.partSize, size));
    r = await go(`/api/clips/${s.id}/parts/${n}`, { method: "PUT", headers: auth(s.token), body: part });
    assert.equal(r.status, 200, `part ${n}: ${await r.text()}`);
  }
  console.log(`uploaded in ${secs()}`);
  r = await go(`/api/clips/${s.id}/complete`, { method: "POST", headers: auth(s.token), body: "{}" });
  assert.equal(r.status, 200, await r.text());
  const jpg = Buffer.from([0xff, 0xd8, 0xff, 0xe0, 0, 0x10, 0x4a, 0x46, 0x49, 0x46, 0, 1, 0xff, 0xd9]);
  r = await go(`/api/clips/${s.id}/thumb`, { method: "PUT", headers: auth(s.token), body: jpg });
  assert.equal(r.status, 200, await r.text());

  r = await go(`/c/${s.id}`, { headers: { "User-Agent": "Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)" } });
  const html = await r.text();
  assert.equal(r.status, 200);
  // The page names the public address (the link domain when there is one), the one the link itself starts with.
  const pub = new URL(s.url).origin;
  assert.ok(html.includes(`<meta property="og:video" content="${pub}/v/${s.id}.mp4">`), "og:video tag");
  assert.ok(html.includes('<meta property="og:video:type" content="video/mp4">'));
  console.log("page has Discord's player tags");

  const t1 = Date.now();
  r = await go(`/v/${s.id}.mp4`);
  assert.equal(r.status, 200);
  const whole = Buffer.from(await r.arrayBuffer());
  assert.equal(whole.length, size, "whole length");
  assert.equal(sha(whole), sha(mp4), "same bytes back");
  console.log(`watched the whole 60 MB in ${((Date.now() - t1) / 1000).toFixed(1)} s, same bytes`);
  for (const [a, b] of [[0, 1], [31_999_000, 33_000_500], [59_000_000, size - 1]]) {
    r = await go(`/v/${s.id}.mp4`, { headers: { Range: `bytes=${a}-${b}` } });
    assert.equal(r.status, 206);
    assert.equal(sha(Buffer.from(await r.arrayBuffer())), sha(mp4.subarray(a, b + 1)), `range ${a}-${b}`);
  }
  console.log("ranges (scrubbing) match");
} finally {
  r = await go(`/api/clips/${s.id}`, { method: "DELETE", headers: auth(s.token) });
  console.log(`deleted: ${r.status}`);
}
assert.equal((await go(`/c/${s.id}`)).status, 404);
console.log(`live check passed in ${secs()}`);
