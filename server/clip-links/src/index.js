// Pulse clip links: clips anyone can watch from a link, that play right inside Discord.
//
// Runs entirely on Cloudflare's free Workers plan, which has no card on file and so can never be billed: when a free
// limit is reached, requests fail for the rest of the day instead of costing anything.
//
// Each shared clip is its own Durable Object (class Clip) with a small SQLite database: the video in 1 MB pieces,
// its picture, and its details. Pulse uploads a clip in 8 MB parts (several requests, so no single one is large),
// gets back a short link like https://<host>/c/Ab3dEf9h, and the clip page carries the tags Discord reads to show a
// player (og:video). Videos stream with range requests, so scrubbing works. Each clip deletes itself with an alarm
// after DAYS days; the uploader can delete it earlier with the token they got.
//
// One more Durable Object (class Ledger) counts what's stored and the uploads per address per day. A new upload that
// would take everything past CAP_BYTES (4 GB of the free plan's 5 GB) is turned away until older clips expire.
//
// Links from before (Catbox videos, /c/<6 letters>-<6 letters>) still open: their page points at Catbox.

import { DurableObject } from "cloudflare:workers";

const ID_CHARS = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
const CHUNK = 1_000_000;          // one stored piece (SQLite rows can be up to 2 MB)
const PART = 8 * CHUNK;           // one upload request
const UNFINISHED_MS = 6 * 3600e3; // an upload that never finishes is cleared after this
let ORIGIN = ""; // this Worker's own address, when PUBLIC_URL isn't set

export default {
  async fetch(req, env) {
    const url = new URL(req.url);
    const p = url.pathname;
    ORIGIN = url.origin;
    try {
      if (req.method === "OPTIONS") return new Response(null, { headers: cors() });
      if (p === "/") return page(env, "Pulse clips", "<p class=\"note\">Clips shared from <a href=\"https://github.com/haisakie/pulse\">Pulse</a> live here for a while.</p>", 200);
      if (p === "/api/clips" && req.method === "POST") return await start(req, env);
      let m;
      if ((m = p.match(/^\/api\/clips\/([A-Za-z0-9]{8})\/parts\/(\d{1,3})$/)) && req.method === "PUT") return clip(env, m[1]).fetch(inner(req, `part/${+m[2]}`));
      if ((m = p.match(/^\/api\/clips\/([A-Za-z0-9]{8})\/complete$/)) && req.method === "POST") return clip(env, m[1]).fetch(inner(req, "complete"));
      if ((m = p.match(/^\/api\/clips\/([A-Za-z0-9]{8})\/thumb$/)) && req.method === "PUT") return clip(env, m[1]).fetch(inner(req, "thumb"));
      if ((m = p.match(/^\/api\/clips\/([A-Za-z0-9]{8})$/)) && req.method === "DELETE") return clip(env, m[1]).fetch(inner(req, "delete"));
      if ((m = p.match(/^\/c\/([A-Za-z0-9]{8})$/)) && req.method === "GET") return await clipPage(env, m[1]);
      if ((m = p.match(/^\/c\/([a-z0-9]{6})(?:-([a-z0-9]{6}))?$/)) && req.method === "GET") return catboxPage(env, url, m[1], m[2]);
      if ((m = p.match(/^\/v\/([A-Za-z0-9]{8})\.mp4$/)) && (req.method === "GET" || req.method === "HEAD")) return clip(env, m[1]).fetch(inner(req, "video"));
      if ((m = p.match(/^\/t\/([A-Za-z0-9]{8})\.jpg$/)) && req.method === "GET") return clip(env, m[1]).fetch(inner(req, "picture"));
      return page(env, "Not found", "<p class=\"note\">There's nothing at this address.</p>", 404);
    } catch (e) {
      return json({ error: limitHit(e) ? LIMIT_MSG : "Something went wrong on the server." }, limitHit(e) ? 503 : 500);
    }
  },
};

const LIMIT_MSG = "Pulse's clip server has reached today's free limit. Try again tomorrow.";
const limitHit = e => /limit|exceeded|quota|SQLITE_FULL|storage/i.test(String(e && (e.message || e)));

function clip(env, id) { return env.CLIP.get(env.CLIP.idFromName(id)); }
function ledger(env) { return env.LEDGER.get(env.LEDGER.idFromName("ledger")); }
// The same request, sent on to a clip's own object (the path there is only ever one the Worker chose).
function inner(req, action) { return new Request(`https://clip/${action}`, req); }

async function start(req, env) {
  const body = await req.json().catch(() => null);
  if (!body) return json({ error: "Bad request." }, 400);
  const size = Math.floor(Number(body.size) || 0);
  const max = Number(env.MAX_BYTES) || 200 * 1048576;
  if (size <= 0) return json({ error: "Bad request." }, 400);
  if (size > max) return json({ error: `Clips can be up to ${Math.round(max / 1048576)} MB. Trim it a little and try again.` }, 413);

  const id = randomId(8);
  const days = Number(env.DAYS) || 7;
  const now = Date.now();
  const exp = now + days * 86400000;
  const r = await ledger(env).reserve({
    id, size, until: now + UNFINISHED_MS,
    who: await sha(req.headers.get("CF-Connecting-IP") || "unknown"),
    day: new Date(now).toISOString().slice(0, 10),
    cap: Number(env.CAP_BYTES) || 4 * 1073741824,
    dailyUploads: Number(env.DAILY_UPLOADS) || 40,
    dailyBytes: Number(env.DAILY_BYTES) || 2 * 1073741824,
  });
  if (r === "daily") return json({ error: "That's the most clips that can be shared from here today. Try again tomorrow." }, 429);
  if (r === "full") return json({ error: "Pulse's space for shared clips is full right now. Older clips expire every day, so try again tomorrow." }, 507);

  const token = randomHex(32);
  await clip(env, id).init({
    id, size, exp,
    title: clean(body.title, 100),
    game: clean(body.game, 60),
    width: clampInt(body.width, 0, 7680),
    height: clampInt(body.height, 0, 4320),
    seconds: Math.max(0, Math.min(Number(body.seconds) || 0, 6 * 3600)),
    created: now,
    tokenHash: await sha(token),
  }, now + UNFINISHED_MS);
  return json({ id, token, partSize: PART, url: `${base(env)}/c/${id}`, expires: new Date(exp).toISOString() });
}

async function clipPage(env, id) {
  const meta = await clip(env, id).info();
  if (!meta || !meta.done)
    return page(env, "Clip not found", "<p class=\"note\">This clip doesn't exist, or it was shared a while ago and has expired.</p>", 404);
  const b = base(env);
  const src = `${b}/v/${id}.mp4`, link = `${b}/c/${id}`;
  const img = meta.thumb ? `${b}/t/${id}.jpg` : "";
  const title = meta.title || (meta.game ? `${meta.game} clip` : "Clip");
  const sub = [meta.game, meta.seconds ? fmtTime(meta.seconds) : null].filter(Boolean).join(", ");
  const w = meta.width || 1920, hgt = meta.height || 1080;
  // Discord reads og:video (and twitter:player) and plays the file inline at full quality.
  const headTags = `
<meta property="og:site_name" content="Pulse">
<meta property="og:type" content="video.other">
<meta property="og:title" content="${esc(title)}">
<meta property="og:url" content="${link}">${img ? `
<meta property="og:image" content="${img}">
<meta name="twitter:image" content="${img}">` : ""}
<meta property="og:video" content="${src}">
<meta property="og:video:url" content="${src}">
<meta property="og:video:secure_url" content="${src}">
<meta property="og:video:type" content="video/mp4">
<meta property="og:video:width" content="${w}">
<meta property="og:video:height" content="${hgt}">
<meta name="twitter:card" content="player">
<meta name="twitter:title" content="${esc(title)}">
<meta name="twitter:player:stream" content="${src}">
<meta name="twitter:player:stream:content_type" content="video/mp4">
<meta name="twitter:player:width" content="${w}">
<meta name="twitter:player:height" content="${hgt}">
<meta name="theme-color" content="#FF4655">`;
  const body = `
<main class="clip">
  <video src="${src}"${img ? ` poster="${img}"` : ""} controls autoplay playsinline preload="metadata" style="aspect-ratio:${w}/${hgt}"></video>
  <div class="meta">
    <div>
      <h1>${esc(title)}</h1>
      ${sub ? `<p class="sub">${esc(sub)}</p>` : ""}
    </div>
    <a class="dl" href="${src}" download="${esc(title)}.mp4">Download</a>
  </div>
</main>`;
  return page(env, title, body, 200, headTags);
}

// ───────── one shared clip ─────────

export class Clip extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.sql = ctx.storage.sql;
  }

  // Only tables of a clip that was really started exist; looking up a made-up address stores nothing.
  exists() { return this.sql.exec("SELECT 1 FROM sqlite_master WHERE type='table' AND name='meta'").toArray().length > 0; }
  meta() {
    if (!this.exists()) return null;
    const row = this.sql.exec("SELECT v FROM meta WHERE k='m'").toArray()[0];
    return row ? JSON.parse(row.v) : null;
  }
  save(m) { this.sql.exec("INSERT OR REPLACE INTO meta (k, v) VALUES ('m', ?)", JSON.stringify(m)); }

  async init(m, clearAt) {
    this.sql.exec("CREATE TABLE IF NOT EXISTS meta (k TEXT PRIMARY KEY, v TEXT NOT NULL)");
    this.sql.exec("CREATE TABLE IF NOT EXISTS chunks (n INTEGER PRIMARY KEY, data BLOB NOT NULL)");
    this.sql.exec("CREATE TABLE IF NOT EXISTS pic (n INTEGER PRIMARY KEY, data BLOB NOT NULL)");
    this.save({ ...m, done: false, thumb: false });
    await this.ctx.storage.setAlarm(clearAt);
  }

  async info() {
    const m = this.meta();
    if (!m || (m.done && Date.now() >= m.exp)) return null;
    const { tokenHash, ...rest } = m;
    return rest;
  }

  async fetch(req) {
    const action = new URL(req.url).pathname.slice(1);
    const m = this.meta();
    if (!m || Date.now() >= m.exp) {
      if (action === "video" || action === "picture") return new Response("Not found", { status: 404 });
      return json({ error: "This clip doesn't exist (or has expired)." }, 404);
    }
    if (action === "video") return m.done ? this.video(req, m) : new Response("Not found", { status: 404 });
    if (action === "picture") {
      const row = this.sql.exec("SELECT data FROM pic WHERE n=0").toArray()[0];
      return row ? new Response(row.data, { headers: { "Content-Type": "image/jpeg", "Cache-Control": "public, max-age=86400" } }) : new Response("Not found", { status: 404 });
    }

    // Everything else needs the token Pulse got when it started the upload.
    const auth = req.headers.get("Authorization") || "";
    const token = auth.startsWith("Bearer ") ? auth.slice(7) : "";
    if (!token || (await sha(token)) !== m.tokenHash) return json({ error: "Not allowed." }, 403);

    if (action.startsWith("part/")) return this.part(req, m, +action.slice(5));
    if (action === "complete") return this.complete(m);
    if (action === "thumb") return this.thumb(req, m);
    if (action === "delete") { await this.clear(); return json({ ok: true }); }
    return json({ error: "Bad request." }, 400);
  }

  async part(req, m, n) {
    if (m.done) return json({ error: "Already finished." }, 409);
    const parts = Math.ceil(m.size / PART);
    if (!(n >= 1 && n <= parts)) return json({ error: "Bad part." }, 400);
    const want = n < parts ? PART : m.size - (parts - 1) * PART;
    const data = new Uint8Array(await req.arrayBuffer());
    if (data.length !== want) return json({ error: "Bad part size." }, 400);
    const first = (n - 1) * (PART / CHUNK);
    // Sent again after a dropped connection: the same pieces are simply replaced.
    this.ctx.storage.transactionSync(() => {
      for (let i = 0, k = first; i < data.length; i += CHUNK, k++)
        this.sql.exec("INSERT OR REPLACE INTO chunks (n, data) VALUES (?, ?)", k, data.buffer.slice(data.byteOffset + i, data.byteOffset + Math.min(i + CHUNK, data.length)));
    });
    return json({ partNumber: n, etag: `p${n}` });
  }

  async complete(m) {
    if (m.done) return json({ id: m.id, ok: true });
    const pieces = Math.ceil(m.size / CHUNK);
    const got = this.sql.exec("SELECT COUNT(*) AS c, COALESCE(SUM(LENGTH(data)), 0) AS b FROM chunks").one();
    if (got.c !== pieces || got.b !== m.size) return json({ error: "The upload is missing a part. Try sharing it again." }, 409);
    // Only MP4 video: the file must start like one ("ftyp" at byte 4).
    const head = new Uint8Array(this.sql.exec("SELECT data FROM chunks WHERE n=0").one().data);
    if (String.fromCharCode(...head.subarray(4, 8)) !== "ftyp") {
      await this.clear();
      return json({ error: "That isn't an MP4 video." }, 415);
    }
    m.done = true;
    this.save(m);
    await this.ctx.storage.setAlarm(m.exp);
    await ledger(this.env).settle(m.id, m.exp);
    return json({ id: m.id, ok: true });
  }

  async thumb(req, m) {
    const data = new Uint8Array(await req.arrayBuffer());
    if (!data.length || data.length > 1_500_000) return json({ error: "Picture too big." }, 413);
    if (data[0] !== 0xff || data[1] !== 0xd8) return json({ error: "Not a JPEG." }, 415);
    this.sql.exec("INSERT OR REPLACE INTO pic (n, data) VALUES (0, ?)", data.buffer.slice(data.byteOffset, data.byteOffset + data.length));
    m.thumb = true;
    this.save(m);
    return json({ ok: true });
  }

  video(req, m) {
    const size = m.size;
    const h = new Headers({
      "Content-Type": "video/mp4",
      "Accept-Ranges": "bytes",
      "Cache-Control": "public, max-age=86400",
      "Access-Control-Allow-Origin": "*",
    });
    let from = 0, to = size - 1, status = 200;
    const range = req.headers.get("Range");
    if (range) {
      const r = range.match(/^bytes=(\d*)-(\d*)$/);
      if (r && (r[1] || r[2])) {
        if (r[1]) { from = +r[1]; if (r[2]) to = Math.min(+r[2], size - 1); }
        else from = Math.max(0, size - +r[2]);
        if (from > to || from >= size) { h.set("Content-Range", `bytes */${size}`); return new Response(null, { status: 416, headers: h }); }
        status = 206;
        h.set("Content-Range", `bytes ${from}-${to}/${size}`);
      }
    }
    h.set("Content-Length", String(to - from + 1));
    if (req.method === "HEAD") return new Response(null, { status, headers: h });

    // One stored piece at a time, so memory stays small however long the clip is.
    const sql = this.sql;
    let k = Math.floor(from / CHUNK);
    const last = Math.floor(to / CHUNK);
    const stream = new ReadableStream({
      pull(c) {
        if (k > last) { c.close(); return; }
        const row = sql.exec("SELECT data FROM chunks WHERE n=?", k).toArray()[0];
        if (!row) { c.error(new Error("missing piece")); return; }
        let bytes = new Uint8Array(row.data);
        const start = k * CHUNK;
        const a = Math.max(0, from - start), b = Math.min(bytes.length, to - start + 1);
        if (a !== 0 || b !== bytes.length) bytes = bytes.slice(a, b);
        c.enqueue(bytes);
        k++;
      },
    }, { highWaterMark: 2 });
    // A fixed length, so the response carries Content-Length (players need the size).
    const fixed = new FixedLengthStream(to - from + 1);
    stream.pipeTo(fixed.writable).catch(() => { });
    return new Response(fixed.readable, { status, headers: h });
  }

  async clear() {
    const m = this.meta();
    await this.ctx.storage.deleteAll();
    if (m) await ledger(this.env).forget(m.id);
  }

  async alarm() {
    const m = this.meta();
    if (m && m.done && Date.now() < m.exp) { await this.ctx.storage.setAlarm(m.exp); return; }
    await this.clear();
  }
}

// ───────── what's stored, and uploads per address ─────────

export class Ledger extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.sql = ctx.storage.sql;
    this.sql.exec("CREATE TABLE IF NOT EXISTS clips (id TEXT PRIMARY KEY, size INTEGER NOT NULL, until INTEGER NOT NULL)");
    this.sql.exec("CREATE TABLE IF NOT EXISTS daily (who TEXT PRIMARY KEY, day TEXT NOT NULL, n INTEGER NOT NULL, bytes INTEGER NOT NULL)");
  }

  // Room for one more clip? "ok", "daily" (this address has shared enough today) or "full" (everything's taken).
  async reserve({ id, size, until, who, day, cap, dailyUploads, dailyBytes }) {
    const now = Date.now();
    this.sql.exec("DELETE FROM clips WHERE until < ?", now);
    this.sql.exec("DELETE FROM daily WHERE day <> ?", day);
    const d = this.sql.exec("SELECT n, bytes FROM daily WHERE who=?", who).toArray()[0] || { n: 0, bytes: 0 };
    if (d.n >= dailyUploads || d.bytes + size > dailyBytes) return "daily";
    const stored = this.sql.exec("SELECT COALESCE(SUM(size), 0) AS s FROM clips").one().s;
    if (stored + size > cap) return "full";
    this.sql.exec("INSERT OR REPLACE INTO clips (id, size, until) VALUES (?, ?, ?)", id, size, until);
    this.sql.exec("INSERT OR REPLACE INTO daily (who, day, n, bytes) VALUES (?, ?, ?, ?)", who, day, d.n + 1, d.bytes + size);
    return "ok";
  }
  async settle(id, until) { this.sql.exec("UPDATE clips SET until=? WHERE id=?", until, id); }
  async forget(id) { this.sql.exec("DELETE FROM clips WHERE id=?", id); }
  async stored() { return this.sql.exec("SELECT COUNT(*) AS n, COALESCE(SUM(size), 0) AS bytes FROM clips WHERE until >= ?", Date.now()).one(); }
}

// ───────── links from before: videos on Catbox ─────────

function catboxPage(env, url, video, picture) {
  const src = `https://files.catbox.moe/${video}.mp4`;
  const img = picture ? `https://files.catbox.moe/${picture}.jpg` : "";
  const link = `${base(env)}/c/${video}${picture ? "-" + picture : ""}`;
  const size = (url.searchParams.get("s") || "").match(/^(\d{2,5})x(\d{2,5})$/);
  const w = size ? Math.min(+size[1], 7680) : 1920, h = size ? Math.min(+size[2], 4320) : 1080;
  const title = clean(url.searchParams.get("t"), 80) || "Clip";
  // Discord reads og:video (and the twitter:player tags) and plays the file inline at full quality.
  const headTags = `
<meta property="og:site_name" content="Pulse">
<meta property="og:type" content="video.other">
<meta property="og:title" content="${esc(title)}">
<meta property="og:url" content="${link}">${img ? `
<meta property="og:image" content="${img}">
<meta name="twitter:image" content="${img}">` : ""}
<meta property="og:video" content="${src}">
<meta property="og:video:url" content="${src}">
<meta property="og:video:secure_url" content="${src}">
<meta property="og:video:type" content="video/mp4">
<meta property="og:video:width" content="${w}">
<meta property="og:video:height" content="${h}">
<meta name="twitter:card" content="player">
<meta name="twitter:title" content="${esc(title)}">
<meta name="twitter:player:stream" content="${src}">
<meta name="twitter:player:stream:content_type" content="video/mp4">
<meta name="twitter:player:width" content="${w}">
<meta name="twitter:player:height" content="${h}">
<meta name="theme-color" content="#FF4655">`;
  const body = `
<main class="clip">
  <video src="${src}"${img ? ` poster="${img}"` : ""} controls autoplay playsinline preload="metadata" style="aspect-ratio:${w}/${h}"></video>
  <div class="meta">
    <h1>${esc(title)}</h1>
    <a class="dl" href="${src}" download>Download</a>
  </div>
</main>`;
  return page(env, title, body, 200, headTags);
}

// ───────── helpers ─────────

function page(env, title, inner, status = 200, headTags = "") {
  const html = `<!DOCTYPE html>
<html lang="en"><head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>${esc(title)}</title>${headTags}
<style>
  :root { color-scheme: dark; }
  * { box-sizing: border-box; }
  body { margin: 0; min-height: 100vh; background: #0B0B0E; color: #F2F2F4; font: 15px/1.5 system-ui, "Segoe UI", sans-serif; display: flex; flex-direction: column; }
  header { padding: 18px 28px; display: flex; align-items: center; gap: 10px; }
  header a { color: #F2F2F4; text-decoration: none; font-weight: 700; letter-spacing: -0.01em; display: flex; align-items: center; gap: 10px; }
  .logo { width: 22px; height: 22px; border-radius: 6px; background: linear-gradient(#FF5D6A, #E8334A); }
  .clip { width: min(1280px, calc(100% - 40px)); margin: 8px auto 48px; }
  video { width: 100%; display: block; background: #000; border-radius: 14px; border: 1px solid rgba(255,255,255,.08); box-shadow: 0 24px 60px rgba(0,0,0,.5); }
  .meta { display: flex; justify-content: space-between; align-items: center; gap: 16px; margin-top: 18px; }
  h1 { font-size: 22px; margin: 0; line-height: 1.25; }
  .sub { margin: 4px 0 0; color: #9A9AA6; }
  .dl { flex: none; color: #F2F2F4; text-decoration: none; padding: 9px 16px; border-radius: 10px; background: #202027; border: 1px solid rgba(255,255,255,.1); }
  .dl:hover { background: #2A2A33; }
  .note { width: min(560px, calc(100% - 40px)); margin: 18vh auto; color: #9A9AA6; text-align: center; }
  .note a { color: #FF6B76; }
</style></head>
<body><header><a href="https://github.com/haisakie/pulse"><span class="logo"></span>Pulse</a></header>${inner}</body></html>`;
  return new Response(html, { status, headers: { "Content-Type": "text/html; charset=utf-8", "Cache-Control": status === 200 ? "public, max-age=300" : "no-store" } });
}

function base(env) { return (env.PUBLIC_URL || ORIGIN).replace(/\/$/, ""); }
function json(o, status = 200) { return new Response(JSON.stringify(o), { status, headers: { "Content-Type": "application/json", ...cors() } }); }
function cors() { return { "Access-Control-Allow-Origin": "*", "Access-Control-Allow-Methods": "GET, POST, PUT, DELETE, OPTIONS", "Access-Control-Allow-Headers": "Authorization, Content-Type" }; }
function esc(s) { return String(s).replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c])); }
function clean(s, max) { return typeof s === "string" ? s.replace(/[\u0000-\u001f]/g, "").trim().slice(0, max) : ""; }
function clampInt(v, lo, hi) { v = Math.round(Number(v) || 0); return Math.max(lo, Math.min(hi, v)); }
function fmtTime(s) { s = Math.round(s); return s >= 60 ? `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}` : `${s} s`; }
function randomId(n) { const b = crypto.getRandomValues(new Uint8Array(n)); return Array.from(b, x => ID_CHARS[x % ID_CHARS.length]).join(""); }
function randomHex(n) { return Array.from(crypto.getRandomValues(new Uint8Array(n)), x => x.toString(16).padStart(2, "0")).join(""); }
async function sha(s) { const d = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s)); return Array.from(new Uint8Array(d), x => x.toString(16).padStart(2, "0")).join(""); }
