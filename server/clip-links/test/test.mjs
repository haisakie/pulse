// End-to-end check of the clip-link Worker on Cloudflare's own local runtime (Miniflare, with SQLite Durable Objects):
// upload a clip of several parts, check the Discord tags on its page, stream it whole and in ranges (across piece
// boundaries), refuse a non-video and a short upload, the 4 GB cap, the daily limit, other people's deletes, and
// clips deleting themselves when they expire.
import { Miniflare } from "miniflare";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { randomBytes } from "node:crypto";

const make = (vars = {}, extra = {}) => new Miniflare({
  modules: true,
  scriptPath: new URL("../src/index.js", import.meta.url).pathname,
  durableObjects: { CLIP: { className: "Clip", useSQLite: true }, LEDGER: { className: "Ledger", useSQLite: true }, ACCOUNTS: { className: "Accounts", useSQLite: true } },
  bindings: { DAYS: "7", MAX_BYTES: String(200 * 1024 * 1024), CAP_BYTES: String(300 * 1024 * 1024), DAILY_UPLOADS: "8", DAILY_BYTES: String(1024 * 1024 * 1024), PUBLIC_URL: "", ...vars },
  compatibilityDate: "2025-06-01",
  ...extra,
});
const H = "http://clips.test";
let mf = make();
const call = (path, init = {}) => mf.dispatchFetch(H + path, { ...init, headers: { "CF-Connecting-IP": "203.0.113.7", ...(init.headers || {}) } });
const auth = t => ({ Authorization: `Bearer ${t}` });

// A real MP4 with filler after it: about 19 MB, so three upload parts and twenty stored pieces.
const real = readFileSync(process.argv[2]);
const mp4 = Buffer.concat([real, randomBytes(19_000_000 - real.length + 12345)]);
console.log(`test clip: ${mp4.length} bytes`);

async function upload(file, meta = {}, ip) {
  const headers = ip ? { "CF-Connecting-IP": ip } : {};
  let r = await call("/api/clips", { method: "POST", headers, body: JSON.stringify({ size: file.length, ...meta }) });
  assert.equal(r.status, 200, await r.clone().text());
  const s = await r.json();
  const parts = [];
  for (let i = 0, n = 1; i < file.length; i += s.partSize, n++) {
    const chunk = file.subarray(i, Math.min(i + s.partSize, file.length));
    r = await call(`/api/clips/${s.id}/parts/${n}`, { method: "PUT", body: chunk, headers: { ...auth(s.token), "Content-Length": String(chunk.length) } });
    assert.equal(r.status, 200, await r.clone().text());
    parts.push(await r.json());
  }
  return { s, parts };
}

// ── Start, parts, complete ──
const { s, parts } = await upload(mp4, { title: "Ace on <Bind>", game: "VALORANT", width: 1920, height: 1080, seconds: 12.4, map: "Bind", agent: "Jett", mode: "Competitive", kills: 5, author: "x_x" });
assert.match(s.id, /^[A-Za-z0-9]{8}$/);
assert.ok(s.token.length >= 32);
assert.equal(parts.length, 3);
console.log("uploaded", s.id, s.url);
// Links read like Medal's: /clips/<name>-<id>; the old /c/<id> form and the bare id still open the same clip.
assert.ok(s.url.endsWith(`/clips/ace-on-bind-${s.id}`), s.url);

// Not finished yet: the link already works (like Medal) and shows the upload, but has no player tags yet
{
  const r0 = await call(`/c/${s.id}`);
  assert.equal(r0.status, 200);
  assert.equal((await call(new URL(s.url).pathname)).status, 200);
  assert.equal((await call(`/clips/${s.id}`)).status, 200);
  assert.equal(r0.headers.get("cache-control"), "no-store");
  const h0 = await r0.text();
  assert.ok(h0.includes("Uploading"), "shows the upload");
  assert.ok(!h0.includes('property="og:video"'), "no player before the video is all there");
  const st = await (await call(`/api/clips/${s.id}/status`)).json();
  assert.equal(st.done, false);
  assert.ok(st.progress > 0.9 && st.progress < 1, `progress ${st.progress}`);
}
// A part sent again (after a dropped connection) just replaces itself
{
  const p2 = mp4.subarray(s.partSize, 2 * s.partSize);
  const r = await call(`/api/clips/${s.id}/parts/2`, { method: "PUT", body: p2, headers: { ...auth(s.token), "Content-Length": String(p2.length) } });
  assert.equal(r.status, 200);
}
// Wrong size, wrong token, part out of range
assert.equal((await call(`/api/clips/${s.id}/parts/1`, { method: "PUT", body: "x", headers: auth(s.token) })).status, 400);
assert.equal((await call(`/api/clips/${s.id}/parts/1`, { method: "PUT", body: "x", headers: auth("nope") })).status, 403);
assert.equal((await call(`/api/clips/${s.id}/parts/9`, { method: "PUT", body: "x", headers: auth(s.token) })).status, 400);

let r = await call(`/api/clips/${s.id}/complete`, { method: "POST", body: JSON.stringify({ parts }), headers: auth(s.token) });
assert.equal(r.status, 200, await r.clone().text());

// Picture
const jpg = Buffer.from([0xff, 0xd8, 0xff, 0xe0, 0, 0x10, 0x4a, 0x46, 0x49, 0x46, 0, 1, 0xff, 0xd9]);
r = await call(`/api/clips/${s.id}/thumb`, { method: "PUT", body: jpg, headers: auth(s.token) });
assert.equal(r.status, 200);
r = await call(`/t/${s.id}.jpg`);
assert.equal(r.status, 200);
assert.equal(Buffer.from(await r.arrayBuffer()).compare(jpg), 0);

assert.deepEqual(await (await call(`/api/clips/${s.id}/status`)).json(), { done: true, progress: 1 });
assert.equal((await call("/api/clips/zzzzzzzz/status")).status, 404);

// ── The page Discord reads ──
r = await call(`/c/${s.id}`, { headers: { "User-Agent": "Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)" } });
assert.equal(r.status, 200);
const html = await r.text();
assert.match(html, new RegExp(`<meta property="og:video" content="${H}/v/${s.id}.mp4">`));
assert.match(html, /<meta property="og:video:type" content="video\/mp4">/);
assert.match(html, /<meta property="og:video:width" content="1920">/);
assert.match(html, new RegExp(`<meta property="og:image" content="${H}/t/${s.id}.jpg">`));
assert.ok(html.includes("Ace on &lt;Bind&gt;"), "title escaped");
assert.ok(!html.includes("<Bind>"), "no raw HTML from the title");
assert.ok(html.includes("Copy link") && html.includes("Download"), "the page's buttons");
assert.ok(html.includes("Vanta"), "branded");
assert.ok(html.includes("Ace on &lt;Bind&gt; - Clipped VALORANT with Vanta"), "Medal-style card title");
{
  const o = await (await call(`/oembed?url=${encodeURIComponent(`${H}/c/${s.id}`)}`)).json();
  const o2 = await (await call(`/oembed?url=${encodeURIComponent(s.url)}`)).json();
  assert.equal(o2.title, o.title);
  assert.equal(o.title, "🔥 Ace on <Bind> - Clipped VALORANT with Vanta");
  assert.ok(o.provider_name.startsWith("Vanta"));
  assert.equal((await call("/oembed?url=nope")).status, 404);
}

// ── Accounts: sign-in steps that don't need Discord itself ──
{
  const nonce = "n".repeat(40);
  assert.equal((await call(`/auth/discord/start?n=${nonce}`, { redirect: "manual" })).status, 503, "not set up without the Discord secrets");
  assert.equal((await call("/auth/discord/start?n=short")).status, 400);
  assert.deepEqual(await (await call(`/api/auth/poll?n=${nonce}`)).json(), { expired: true }, "a code that never started");
  assert.equal((await call("/api/me")).status, 401);
  assert.equal((await call("/api/me", { headers: { Authorization: "Session nope" } })).status, 401);
  assert.equal((await call("/u/nobody")).status, 404);
  r = await call(`/auth/discord/callback?state=${nonce}&code=x`);
  assert.equal(r.status, 400, "a callback for a sign-in that wasn't started");
}

// ── Accounts: the whole sign-in with a stand-in for Discord ──
{
  const fakeDiscord = async req => {
    const u = new URL(req.url);
    if (u.hostname === "discord.com" && u.pathname === "/api/v10/oauth2/token") {
      const f = new URLSearchParams(await req.text());
      assert.equal(f.get("client_secret"), "shh");
      assert.equal(f.get("code"), "good-code");
      return Response.json({ access_token: "at", token_type: "Bearer" });
    }
    if (u.hostname === "discord.com" && u.pathname === "/api/v10/users/@me") return Response.json({ id: "80351110224678912", username: "X_x", global_name: "x_x", avatar: null });
    return new Response("not here", { status: 404 });
  };
  const m3 = make({ DISCORD_CLIENT_ID: "123", DISCORD_CLIENT_SECRET: "shh" }, { outboundService: fakeDiscord });
  const c3 = (path, init = {}) => m3.dispatchFetch(H + path, { ...init, headers: { "CF-Connecting-IP": "203.0.113.9", ...(init.headers || {}) } });
  const nonce = "abcDEF0123456789_-abcDEF0123456789xyz";
  let r3 = await c3(`/auth/discord/start?n=${nonce}`, { redirect: "manual" });
  assert.equal(r3.status, 302);
  const to = new URL(r3.headers.get("Location"));
  assert.equal(to.hostname, "discord.com");
  assert.equal(to.searchParams.get("state"), nonce);
  assert.equal(to.searchParams.get("scope"), "identify");
  assert.deepEqual(await (await c3(`/api/auth/poll?n=${nonce}`)).json(), { waiting: true });
  r3 = await c3(`/auth/discord/callback?state=${nonce}&code=good-code`);
  assert.equal(r3.status, 200, await r3.clone().text());
  assert.ok((await r3.text()).includes("signed in, x_x"));
  const got = await (await c3(`/api/auth/poll?n=${nonce}`)).json();
  assert.equal(got.user.username, "x_x");
  assert.match(got.session, /^[0-9a-f]{64}$/);
  assert.deepEqual(await (await c3(`/api/auth/poll?n=${nonce}`)).json(), { expired: true }, "handed out once");
  const sess = { Authorization: `Session ${got.session}` };
  const meR = await (await c3("/api/me", { headers: sess })).json();
  assert.equal(meR.user.name, "x_x");
  assert.ok(meR.user.avatar.startsWith("https://cdn.discordapp.com/embed/avatars/"));
  // A clip shared while signed in belongs to the account and shows on the profile.
  r3 = await c3("/api/clips", { method: "POST", headers: sess, body: JSON.stringify({ size: 1000, title: "Ace", game: "VALORANT", author: "x_x" }) });
  assert.equal(r3.status, 200);
  const started = await r3.json();
  const mine = await (await c3("/api/me", { headers: sess })).json();
  assert.equal(mine.clips.length, 1);
  assert.equal(mine.clips[0].id, started.id);
  const prof = await (await c3("/u/x_x")).text();
  assert.ok(prof.includes("@x_x") && prof.includes(`/t/${started.id}.jpg`));
  // Someone else's clip isn't theirs.
  r3 = await c3("/api/clips", { method: "POST", body: JSON.stringify({ size: 1000, title: "Other" }) });
  assert.equal((await (await c3("/api/me", { headers: sess })).json()).clips.length, 1);
  // Sign out, then delete.
  await c3("/api/me/signout", { method: "POST", headers: sess });
  assert.equal((await c3("/api/me", { headers: sess })).status, 401);
  const n2 = "zzzDEF0123456789_-abcDEF0123456789xyz";
  await c3(`/auth/discord/start?n=${n2}`, { redirect: "manual" });
  await c3(`/auth/discord/callback?state=${n2}&code=good-code`);
  const s2 = { Authorization: `Session ${(await (await c3(`/api/auth/poll?n=${n2}`)).json()).session}` };
  assert.equal((await c3("/api/me", { method: "DELETE", headers: s2 })).status, 200);
  assert.equal((await c3("/api/me", { headers: s2 })).status, 401);
  assert.equal((await c3("/u/x_x")).status, 404, "deleted accounts are gone");
  await m3.dispose();
}

// ── The page people open: views (not bots), map and agent, the Vanta badge ──
{
  const human = { headers: { "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/131" } };
  await call(`/c/${s.id}`, human);
  const page2 = await (await call(`/c/${s.id}`, human)).text();
  assert.ok(page2.includes("2 views"), "two people opened it (Discord's bot doesn't count)");
  for (const chip of ["VALORANT", "Bind", "Jett", "Competitive"]) assert.ok(page2.includes(`<span class="chip">${chip}</span>`), chip);
  assert.ok(page2.includes("Clipped with Vanta</a>"), "the badge on the player");
  assert.ok(page2.includes("Ace in this clip"));
  assert.match(page2, /<meta property="og:description" content="x_x · VALORANT · Bind · Jett · Ace · Clipped with Vanta">/);
  assert.ok(page2.includes("x_x clipped this with Vanta."));
}

// ── The embed copy: Discord gets the small 1280-wide video, the page keeps the full one ──
{
  const small = Buffer.concat([real, randomBytes(2_345_678)]);
  assert.equal((await call(`/s/${s.id}.mp4`)).status, 404, "no embed copy yet");
  assert.equal((await call(`/api/clips/${s.id}/small?w=1280&h=720`, { method: "PUT", body: small })).status, 403, "needs the token");
  assert.equal((await call(`/api/clips/${s.id}/small?w=1280&h=720`, { method: "PUT", body: randomBytes(5000), headers: auth(s.token) })).status, 415);
  r = await call(`/api/clips/${s.id}/small?w=1280&h=720`, { method: "PUT", body: small, headers: auth(s.token) });
  assert.equal(r.status, 200, await r.clone().text());
  r = await call(`/s/${s.id}.mp4`);
  assert.equal(r.status, 200);
  assert.equal(Buffer.from(await r.arrayBuffer()).compare(small), 0);
  r = await call(`/s/${s.id}.mp4`, { headers: { Range: "bytes=999990-1000009" } });
  assert.equal(r.status, 206);
  assert.equal(Buffer.from(await r.arrayBuffer()).compare(small.subarray(999990, 1000010)), 0);
  const h2 = await (await call(`/c/${s.id}`)).text();
  assert.match(h2, new RegExp(`<meta property="og:video" content="${H}/s/${s.id}.mp4">`));
  assert.match(h2, /<meta property="og:video:width" content="1280">/);
  assert.match(h2, /<meta property="og:video:height" content="720">/);
  assert.match(h2, /<meta property="og:image:width" content="1280">/);
  assert.match(h2, new RegExp(`<video id="v" src="${H}/v/${s.id}.mp4"`), "the page plays the full copy");
}

// ── Watching: whole file, ranges inside a piece, across pieces, open-ended, from the end, past the end ──
r = await call(`/v/${s.id}.mp4`);
assert.equal(r.status, 200);
assert.equal(r.headers.get("content-type"), "video/mp4");
assert.equal(r.headers.get("content-length"), String(mp4.length));
assert.equal(Buffer.from(await r.arrayBuffer()).compare(mp4), 0, "same bytes back");
for (const [a, b] of [[100, 199], [999_990, 1_000_009], [2_500_000, 7_999_999], [7_999_999, 8_000_000], [0, 0]]) {
  r = await call(`/v/${s.id}.mp4`, { headers: { Range: `bytes=${a}-${b}` } });
  assert.equal(r.status, 206);
  assert.equal(r.headers.get("content-range"), `bytes ${a}-${b}/${mp4.length}`);
  assert.equal(Buffer.from(await r.arrayBuffer()).compare(mp4.subarray(a, b + 1)), 0, `range ${a}-${b}`);
}
r = await call(`/v/${s.id}.mp4`, { headers: { Range: "bytes=18000000-" } });
assert.equal(r.status, 206);
assert.equal(Buffer.from(await r.arrayBuffer()).compare(mp4.subarray(18_000_000)), 0);
r = await call(`/v/${s.id}.mp4`, { headers: { Range: "bytes=-500" } });
assert.equal(Buffer.from(await r.arrayBuffer()).compare(mp4.subarray(mp4.length - 500)), 0);
assert.equal((await call(`/v/${s.id}.mp4`, { headers: { Range: `bytes=${mp4.length}-` } })).status, 416);
r = await call(`/v/${s.id}.mp4`, { method: "HEAD" });
assert.equal(r.headers.get("content-length"), String(mp4.length));
// Made-up addresses
assert.equal((await call("/c/zzzzzzzz")).status, 404);
assert.equal((await call("/v/zzzzzzzz.mp4")).status, 404);
assert.equal((await call("/api/clips/zzzzzzzz", { method: "DELETE", headers: auth("x") })).status, 404);

// ── Refused uploads ──
// Not a video: refused and removed
{
  const junk = Buffer.alloc(64, 0x41);
  r = await call("/api/clips", { method: "POST", body: JSON.stringify({ size: 64 }) });
  const bad = await r.json();
  await call(`/api/clips/${bad.id}/parts/1`, { method: "PUT", body: junk, headers: auth(bad.token) });
  r = await call(`/api/clips/${bad.id}/complete`, { method: "POST", body: "{}", headers: auth(bad.token) });
  assert.equal(r.status, 415);
  assert.equal((await call(`/c/${bad.id}`)).status, 404);
}
// Finished early (a part missing)
{
  r = await call("/api/clips", { method: "POST", body: JSON.stringify({ size: 9_000_000 }) });
  const half = await r.json();
  const p1 = mp4.subarray(0, half.partSize);
  await call(`/api/clips/${half.id}/parts/1`, { method: "PUT", body: p1, headers: auth(half.token) });
  r = await call(`/api/clips/${half.id}/complete`, { method: "POST", body: "{}", headers: auth(half.token) });
  assert.equal(r.status, 409);
  assert.equal((await call(`/api/clips/${half.id}`, { method: "DELETE", headers: auth(half.token) })).status, 200);
}
// Too big
assert.equal((await call("/api/clips", { method: "POST", body: JSON.stringify({ size: 300 * 1024 * 1024 }) })).status, 413);

// ── The free-plan cap (300 MB here; 19 MB already stored) ──
r = await call("/api/clips", { method: "POST", body: JSON.stringify({ size: 190 * 1024 * 1024 }), headers: { "CF-Connecting-IP": "198.51.100.1" } });
assert.equal(r.status, 200, "fits");
const big = await r.json();
r = await call("/api/clips", { method: "POST", body: JSON.stringify({ size: 100 * 1024 * 1024 }), headers: { "CF-Connecting-IP": "198.51.100.2" } });
assert.equal(r.status, 507, "past the cap");
assert.match((await r.json()).error, /full right now/);
// Deleting frees the space again
assert.equal((await call(`/api/clips/${big.id}`, { method: "DELETE", headers: auth(big.token) })).status, 200);
r = await call("/api/clips", { method: "POST", body: JSON.stringify({ size: 100 * 1024 * 1024 }), headers: { "CF-Connecting-IP": "198.51.100.2" } });
assert.equal(r.status, 200, "fits after a delete");

// ── Tracker lookups: refused politely without the server's key, bad requests never reach the API ──
assert.equal((await call("/api/val/v2/account/Name/TAG")).status, 503);
{
  const m2 = make({ HENRIK_KEY: "test" });
  const bad = await m2.dispatchFetch(H + "/api/val/v1/raw", { method: "POST", body: JSON.stringify({ type: "store", value: "x", region: "na" }) });
  assert.equal(bad.status, 400);
  assert.equal((await m2.dispatchFetch(H + "/api/val/v3/anything")).status, 404);
  await m2.dispose();
}

// ── Links from before still open, pointing at Catbox ──
r = await call("/c/ab12cd-ef34gh?s=1280x720&t=Old");
assert.equal(r.status, 200);
assert.ok((await r.text()).includes('<meta property="og:video" content="https://files.catbox.moe/ab12cd.mp4">'));

// ── Daily limit per address ──
let refused = false;
for (let i = 0; i < 10 && !refused; i++) refused = (await call("/api/clips", { method: "POST", body: JSON.stringify({ size: 10 }) })).status === 429;
assert.ok(refused, "daily limit applies");

// ── Delete: wrong token refused, right token works ──
assert.equal((await call(`/api/clips/${s.id}`, { method: "DELETE", headers: auth("nope") })).status, 403);
assert.equal((await call(`/api/clips/${s.id}`, { method: "DELETE", headers: auth(s.token) })).status, 200);
assert.equal((await call(`/c/${s.id}`)).status, 404);
assert.equal((await call(`/v/${s.id}.mp4`)).status, 404);
await mf.dispose();

// ── Expiry: a clip that lasts 2 seconds is gone after, and its space is free again ──
mf = make({ DAYS: String(2 / 86400), CAP_BYTES: String(30 * 1000 * 1000) });
const short = await upload(mp4, {}, "192.0.2.1");
r = await call(`/api/clips/${short.s.id}/complete`, { method: "POST", body: "{}", headers: auth(short.s.token) });
assert.equal(r.status, 200);
assert.equal((await call(`/c/${short.s.id}`)).status, 200);
assert.equal((await call("/api/clips", { method: "POST", body: JSON.stringify({ size: 19_000_000 }) })).status, 507, "full while it's there");
await new Promise(ok => setTimeout(ok, 3500));
assert.equal((await call(`/c/${short.s.id}`)).status, 404, "expired");
assert.equal((await call(`/v/${short.s.id}.mp4`)).status, 404, "expired video");
r = await call("/api/clips", { method: "POST", body: JSON.stringify({ size: 19_000_000 }) });
assert.equal(r.status, 200, "space is back after expiry");
await mf.dispose();

console.log("clip links: all checks passed");
