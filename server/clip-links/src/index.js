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
const SMALL_MAX = 40 * CHUNK;     // the embed copy, sent in one request
const UNFINISHED_MS = 6 * 3600e3; // an upload that never finishes is cleared after this
let ORIGIN = ""; // this Worker's own address, when PUBLIC_URL isn't set

export default {
  async fetch(req, env, ctx) {
    const url = new URL(req.url);
    const p = url.pathname;
    ORIGIN = url.origin;
    try {
      if (req.method === "OPTIONS") return new Response(null, { headers: cors() });
      if (p === "/") return page(env, "Vanta clips", `<p class="note">Clips shared from <a href="${APP_URL}">Vanta</a> live here for a while.</p>`, 200);
      if (p === "/api/clips" && req.method === "POST") return await start(req, env);
      let m;
      if ((m = p.match(/^\/api\/clips\/([A-Za-z0-9]{8})\/parts\/(\d{1,3})$/)) && req.method === "PUT") return clip(env, m[1]).fetch(inner(req, `part/${+m[2]}`));
      if ((m = p.match(/^\/api\/clips\/([A-Za-z0-9]{8})\/complete$/)) && req.method === "POST") return clip(env, m[1]).fetch(inner(req, "complete"));
      if ((m = p.match(/^\/api\/clips\/([A-Za-z0-9]{8})\/thumb$/)) && req.method === "PUT") return clip(env, m[1]).fetch(inner(req, "thumb"));
      if ((m = p.match(/^\/api\/clips\/([A-Za-z0-9]{8})\/small$/)) && req.method === "PUT") return clip(env, m[1]).fetch(inner(req, "small" + url.search));
      if ((m = p.match(/^\/api\/clips\/([A-Za-z0-9]{8})$/)) && req.method === "DELETE") return clip(env, m[1]).fetch(inner(req, "delete"));
      if ((m = p.match(/^\/api\/clips\/([A-Za-z0-9]{8})\/status$/)) && req.method === "GET") return await status(env, m[1]);
      // Links read like Medal's: /clips/<the clip's name>-<id>. Only the id counts, so a renamed clip's old link still opens.
      if ((m = p.match(/^\/clips\/(?:[a-z0-9-]{0,80}-)?([A-Za-z0-9]{8})$/)) && req.method === "GET") return await clipPage(env, m[1], req);
      if ((m = p.match(/^\/c\/([A-Za-z0-9]{8})$/)) && req.method === "GET") return await clipPage(env, m[1], req);
      if (p === "/oembed" && req.method === "GET") return await oembed(env, url);
      if (p.startsWith("/api/val/")) return await valorant(req, env, url, ctx);
      if ((m = p.match(/^\/c\/([a-z0-9]{6})(?:-([a-z0-9]{6}))?$/)) && req.method === "GET") return catboxPage(env, url, m[1], m[2]);
      if ((m = p.match(/^\/v\/([A-Za-z0-9]{8})\.mp4$/)) && (req.method === "GET" || req.method === "HEAD")) return clip(env, m[1]).fetch(inner(req, "video"));
      if ((m = p.match(/^\/s\/([A-Za-z0-9]{8})\.mp4$/)) && (req.method === "GET" || req.method === "HEAD")) return clip(env, m[1]).fetch(inner(req, "smallvideo"));
      if ((m = p.match(/^\/t\/([A-Za-z0-9]{8})\.jpg$/)) && req.method === "GET") return clip(env, m[1]).fetch(inner(req, "picture"));
      return page(env, "Not found", "<p class=\"note\">There's nothing at this address.</p>", 404);
    } catch (e) {
      return json({ error: limitHit(e) ? LIMIT_MSG : "Something went wrong on the server." }, limitHit(e) ? 503 : 500);
    }
  },
};

const LIMIT_MSG = "Vanta's clip server has reached today's free limit. Try again tomorrow.";
const APP_NAME = "Vanta";
const SITE_LINE = "Vanta - Clip what just happened with one key";
const MARK = "data:image/png;base64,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";
const APP_URL = "https://vanta-gg.github.io/";
// The app itself (Vanta.exe from v0.8.0, Pulse.exe before): the site's Download button decides, so this stays right.
const DOWNLOAD_URL = "https://vanta-gg.github.io/#download";
// Link previewers (Discord, Twitter/X, Slack, Telegram, WhatsApp, iMessage...): they read the page once and keep what
// they saw, so a clip still uploading makes them wait a little for it instead of caching an empty card.
const BOT = /discordbot|twitterbot|slackbot|telegrambot|whatsapp|facebookexternalhit|linkedinbot|embedly|skypeuripreview|applebot|iframely|redditbot|vkshare|bot\b/i;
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
  if (r === "full") return json({ error: "Vanta's space for shared clips is full right now. Older clips expire every day, so try again tomorrow." }, 507);

  const token = randomHex(32);
  await clip(env, id).init({
    id, size, exp,
    title: clean(body.title, 100),
    game: clean(body.game, 60),
    author: clean(body.author, 32),
    width: clampInt(body.width, 0, 7680),
    height: clampInt(body.height, 0, 4320),
    seconds: Math.max(0, Math.min(Number(body.seconds) || 0, 6 * 3600)),
    // What the clip shows (from the match it was clipped in), like Medal's page: map, agent or hero, mode.
    map: clean(body.map, 40),
    agent: clean(body.agent, 40),
    mode: clean(body.mode, 40),
    kills: clampInt(body.kills, 0, 99),
    views: 0,
    created: now,
    tokenHash: await sha(token),
  }, now + UNFINISHED_MS);
  return json({ id, token, partSize: PART, url: clipUrl(env, id, clean(body.title, 100)), expires: new Date(exp).toISOString() });
}

// Is the clip finished, and how far along is its upload? (The clip page polls this while it's uploading.)
async function status(env, id) {
  const st = await clip(env, id).progress();
  if (!st) return json({ error: "This clip doesn't exist (or has expired)." }, 404);
  return new Response(JSON.stringify(st), { headers: { "Content-Type": "application/json", "Cache-Control": "no-store", ...cors() } });
}

async function clipPage(env, id, req) {
  const obj = clip(env, id);
  let meta = await obj.info();
  // The link is handed out the moment an upload starts (like Medal), so it can be pasted right away. A link preview
  // bot that comes while it's still uploading waits for it (up to 9 s), so Discord gets the player, not an empty card.
  if (meta && !meta.done && BOT.test(req.headers.get("User-Agent") || "")) {
    for (let i = 0; i < 18 && meta && !meta.done; i++) {
      await new Promise(ok => setTimeout(ok, 500));
      meta = await obj.info();
    }
  }
  const bot = BOT.test(req.headers.get("User-Agent") || "");
  if (meta && meta.done && !bot) meta.views = await obj.view();
  if (!meta)
    return page(env, "Clip not found", `<p class="note">This clip doesn't exist, or it was shared a while ago and has expired.</p>`, 404);
  const b = base(env);
  const src = `${b}/v/${id}.mp4`, link = clipUrl(env, id, meta.title);
  const img = meta.thumb ? `${b}/t/${id}.jpg` : "";
  const title = meta.title || (meta.game ? `${meta.game} clip` : "Clip");
  const w = meta.width || 1920, hgt = meta.height || 1080;
  // What Discord gets: the embed copy (1280 wide, small enough that it plays in the chat) when the app sent one.
  const es = meta.small ? `${b}/s/${id}.mp4` : src;
  const ew = meta.small?.width || w, eh = meta.small?.height || hgt;
  // Size trial, part two: Discord shows a link that *is* a video (like an uploaded file) bigger than a page's card.
  // ?v=7 sends Discord's bot to the video file; ?v=8 hands it the video itself. People still get the page.
  const tv = new URL(req.url).searchParams.get("v");
  if (meta.done && (tv === "7" || tv === "8") && BOT.test(req.headers.get("User-Agent") || "")) {
    if (tv === "7") return Response.redirect(es, 302);
    return obj.fetch(inner(req, meta.small ? "smallvideo" : "video"));
  }
  const facts = [meta.seconds ? fmtTime(meta.seconds) : null, ago(meta.created), meta.done ? expiresIn(meta.exp) : null].filter(Boolean);
  // Like Medal's cards in Discord: the site line, the clipper's name, then "👊 3K - Clipped VALORANT with Vanta".
  const card = cardTitle(meta);
  const who = meta.author || "";
  const og = `
<link rel="alternate" type="application/json+oembed" href="${b}/oembed?url=${encodeURIComponent(link)}" title="${esc(card)}">
<meta property="og:site_name" content="${esc(SITE_LINE)}">
<meta property="og:title" content="${esc(card)}">
<meta property="og:description" content="${esc(describe(meta, title, who))}">${who ? `
<meta name="author" content="${esc(who)}">` : ""}
<meta property="og:url" content="${link}">${img ? `
<meta property="og:image" content="${img}">
<meta property="og:image:width" content="${ew}">
<meta property="og:image:height" content="${eh}">
<meta name="twitter:image" content="${img}">` : ""}
<meta name="theme-color" content="#8B5CF6">`;
  // Discord reads og:video (and twitter:player) and plays it inline: the embed copy if there is one. Only once it's all there.
  const video = meta.done ? `
<meta property="og:type" content="video.other">
<meta property="og:video" content="${es}">
<meta property="og:video:url" content="${es}">
<meta property="og:video:secure_url" content="${es}">
<meta property="og:video:type" content="video/mp4">
<meta property="og:video:width" content="${ew}">
<meta property="og:video:height" content="${eh}">
<meta name="twitter:card" content="player">
<meta name="twitter:title" content="${esc(card)}">
<meta name="twitter:player:stream" content="${es}">
<meta name="twitter:player:stream:content_type" content="video/mp4">
<meta name="twitter:player:width" content="${ew}">
<meta name="twitter:player:height" content="${eh}">` : `
<meta property="og:type" content="website">
<meta name="twitter:card" content="summary_large_image">`;
  const player = meta.done
    ? `<video id="v" src="${src}"${img ? ` poster="${img}"` : ""} controls autoplay playsinline preload="metadata"></video>`
    : `<div class="wait"${img ? ` style="background-image:url('${img}')"` : ""}>
        <div class="wait-in"><div class="spin"></div><b>Uploading…</b><span id="pct">This clip will play here in a moment.</span></div>
      </div>`;
  const body = `
<main class="wrap">
  <section class="main">
    <div class="player" style="aspect-ratio:${w}/${hgt}">${player}<a class="made" href="${APP_URL}"><img src="${MARK}" alt="" width="16" height="16">Clipped with ${APP_NAME}</a></div>
    <div class="info">
      <h1>${esc(title)}</h1>
      <div class="row">
        <div class="facts">${who ? `<b class="who">${esc(who)}</b><i>·</i>` : ""}${[meta.game, meta.map, meta.agent, meta.mode].filter(Boolean).map(c => `<span class="chip">${esc(c)}</span>`).join("")}${(meta.views ? [plural(meta.views, "view")] : []).concat(facts).map(f => `<span>${esc(f)}</span>`).join(`<i>·</i>`)}</div>
        <div class="acts">
          <button class="btn" id="copy" type="button">${ICON_LINK}<span>Copy link</span></button>
          ${meta.done ? `<a class="btn" href="${src}" download="${esc(fileName(title))}.mp4">${ICON_DL}<span>Download</span></a>` : ""}
        </div>
      </div>
    </div>
  </section>
  <aside class="side">
    <div class="card cta">
      <div class="brand big"><img class="mark" src="${MARK}" alt="" width="30" height="30">${APP_NAME}</div>
      <p>${who ? `${esc(who)} clipped this with ${APP_NAME}. ` : ""}Instant replays, auto-clipped kills and links that play right inside Discord. Free.</p>
      <a class="btn primary" href="${DOWNLOAD_URL}">${ICON_DL}<span>Download ${APP_NAME}</span></a>
    </div>
    <div class="card tips">
      <h3>About this clip</h3>
      <ul>
        <li>Plays in Discord with no Nitro</li>
        <li>${meta.done ? esc(expiresIn(meta.exp, true)) : "Link works as soon as it finishes uploading"}</li>
        <li>${w}×${hgt}${meta.seconds ? ` · ${esc(fmtTime(meta.seconds))}` : ""}</li>${meta.kills ? `
        <li>${meta.kills >= 5 ? "Ace" : plural(meta.kills, "kill")} in this clip</li>` : ""}
      </ul>
    </div>
  </aside>
</main>
<script>
const link = ${JSON.stringify(link)};
document.getElementById("copy").onclick = async e => {
  const t = e.currentTarget.querySelector("span");
  try { await navigator.clipboard.writeText(link); t.textContent = "Copied"; } catch { prompt("Copy this link", link); }
  setTimeout(() => t.textContent = "Copy link", 1600);
};
${meta.done ? "" : `(async function poll() {
  try {
    const r = await fetch("/api/clips/${id}/status", { cache: "no-store" });
    if (r.ok) {
      const s = await r.json();
      if (s.done) return location.reload();
      document.getElementById("pct").textContent = Math.round(s.progress * 100) + "% uploaded";
    }
  } catch {}
  setTimeout(poll, 1500);
})();`}
</script>`;
  // Size trial: ?v=1..6 give Discord different tag sets for the same clip (Discord caches per address, so each is
  // fresh), to find which one it shows biggest. No ?v: the card as it is.
  const trial = embedTrial(new URL(req.url).searchParams.get("v"), { meta, title, who, card, link, img, es, ew, eh });
  return page(env, title, body, 200, trial ?? og + video, trial ? "no-store" : meta.done ? "public, max-age=300" : "no-store");
}

// ───────── the VALORANT tracker, for everyone, with no key of their own ─────────
// Vanta's tracker looks players up through the HenrikDev API (the community VALORANT API web trackers use). One key,
// kept as this Worker's secret (HENRIK_KEY), serves every copy of Vanta, so players only type a Riot ID. Answers are
// cached at Cloudflare's edge: a finished match never changes (kept 30 days), an account for a day, rank and match
// lists for 2 minutes, so popular lookups cost nothing and the key stays under its limit.
const VAL_API = "https://api.henrikdev.xyz";
const RAW_TYPES = new Set(["matchhistory", "matchdetails", "mmr", "competitiveupdates"]);
const REGIONS = new Set(["na", "eu", "ap", "kr", "latam", "br"]);

async function valorant(req, env, url, ctx) {
  if (!env.HENRIK_KEY) return json({ error: "The tracker's web lookups aren't set up on this server yet." }, 503);
  const p = url.pathname.slice("/api/val".length);
  let upstream, init = { headers: { Authorization: env.HENRIK_KEY, Accept: "application/json", "User-Agent": "Vanta tracker" } }, ttl, key;
  let m;
  if (req.method === "GET" && (m = p.match(/^\/v2\/account\/([^/]{1,96})\/([^/]{1,24})$/))) {
    upstream = `${VAL_API}/valorant/v2/account/${m[1]}/${m[2]}`;
    ttl = 86400; key = `acct/${decodeURIComponent(m[1]).toLowerCase()}/${decodeURIComponent(m[2]).toLowerCase()}`;
  } else if (req.method === "POST" && p === "/v1/raw") {
    const b = await req.json().catch(() => null);
    const values = b && (Array.isArray(b.value) ? b.value : [b.value]);
    if (!b || !RAW_TYPES.has(b.type) || !REGIONS.has(b.region) || !values.length || values.length > 10
        || !values.every(v => typeof v === "string" && /^[0-9a-f-]{36}$/i.test(v))
        || (b.queries && !/^\?[A-Za-z0-9=&_-]{0,120}$/.test(b.queries)))
      return json({ error: "Bad request." }, 400);
    upstream = `${VAL_API}/valorant/v1/raw`;
    init.method = "POST";
    init.headers["Content-Type"] = "application/json";
    init.body = JSON.stringify({ type: b.type, value: b.value, region: b.region, queries: b.queries || "" });
    ttl = b.type === "matchdetails" ? 30 * 86400 : 120;
    key = `raw/${b.type}/${b.region}/${values.join(",")}/${b.queries || ""}`;
  } else return json({ error: "Not found." }, 404);

  const cacheKey = new Request(`https://cache.vanta/${encodeURIComponent(key)}`);
  const cache = caches.default;
  const hit = await cache.match(cacheKey);
  if (hit) return new Response(hit.body, { status: 200, headers: { "Content-Type": "application/json", "X-Cache": "hit", ...cors() } });
  const r = await fetch(upstream, init);
  const text = await r.text();
  if (!r.ok) return new Response(text || JSON.stringify({ error: "Lookup failed." }), { status: r.status, headers: { "Content-Type": "application/json", ...(r.headers.get("Retry-After") ? { "Retry-After": r.headers.get("Retry-After") } : {}), ...cors() } });
  const out = new Response(text, { headers: { "Content-Type": "application/json", "Cache-Control": `public, max-age=${ttl}` } });
  if (ctx && ctx.waitUntil) ctx.waitUntil(cache.put(cacheKey, out.clone())); else await cache.put(cacheKey, out.clone());
  return new Response(text, { headers: { "Content-Type": "application/json", "X-Cache": "miss", ...cors() } });
}

function embedTrial(v, { meta, title, who, card, link, img, es, ew, eh }) {
  if (!meta.done || !/^[1-6]$/.test(v || "")) return null;
  const n = +v;
  const line = [who, meta.game].filter(Boolean).join(" · ");
  // 1: exactly Medal's tag set (no oEmbed, no colour, no author, no stream tags), 1280×720.
  // 2: Medal's set plus our purple bar. 3: video and picture only, no text at all.
  // 4: Medal's set declared 1920×1080. 5: Medal's set with the picture declared 1920×1080 and the video 1280×720.
  // 6: Medal's set with twitter:card summary_large_image instead of player.
  const big = n === 4, vw = big ? 1920 : 1280, vh = big ? 1080 : 720;
  const iw = n === 5 || big ? 1920 : 1280, ih = n === 5 || big ? 1080 : 720;
  const text = n === 3 ? "" : `
<meta property="og:title" content="${esc(title)}">
<meta property="og:description" content="${esc(line || title)}">
<meta property="og:site_name" content="${APP_NAME}">
<meta name="twitter:title" content="${esc(title)}">
<meta name="twitter:description" content="${esc(line || title)}">`;
  return `${text}
<meta property="og:url" content="${link}">${img ? `
<meta property="og:image" content="${img}">
<meta property="og:image:secure_url" content="${img}">
<meta property="og:image:type" content="image/jpeg">
<meta property="og:image:width" content="${iw}">
<meta property="og:image:height" content="${ih}">
<meta name="twitter:image" content="${img}">` : ""}
<meta property="og:video" content="${es}">
<meta property="og:video:secure_url" content="${es}">
<meta property="og:video:type" content="video/mp4">
<meta property="og:video:width" content="${vw}">
<meta property="og:video:height" content="${vh}">
<meta property="og:type" content="video.other">
<meta name="twitter:card" content="${n === 6 ? "summary_large_image" : "player"}">${n === 2 ? `
<meta name="theme-color" content="#8B5CF6">` : ""}`;
}

// oEmbed: where Discord reads the name line above the title (the clipper, like Medal's username) and the site.
async function oembed(env, url) {
  const m = (url.searchParams.get("url") || "").match(/\/(?:c|clips\/(?:[a-z0-9-]{0,80}-)?)\/?([A-Za-z0-9]{8})(?:[?#].*)?$/);
  const meta = m ? await clip(env, m[1]).info() : null;
  if (!meta) return json({ error: "Not found." }, 404);
  const title = meta.title || (meta.game ? `${meta.game} clip` : "Clip");
  const o = {
    version: "1.0", type: "video", provider_name: SITE_LINE, provider_url: APP_URL,
    title: cardTitle(meta),
    width: meta.width || 1920, height: meta.height || 1080,
  };
  if (meta.author) { o.author_name = meta.author; o.author_url = clipUrl(env, m[1], meta.title); }
  return new Response(JSON.stringify(o), { headers: { "Content-Type": "application/json", "Cache-Control": "public, max-age=300", ...cors() } });
}

// The card's title, like Medal's: "👊 3K - Clipped VALORANT with Vanta". A clip with no name of its own (just the
// game's) says the game once: "Clipped VALORANT with Vanta", not "VALORANT - Clipped VALORANT with Vanta".
function cardTitle(meta) {
  const game = meta.game || "";
  const t = String(meta.title || "").trim();
  const plain = !t || (game && (t.toLowerCase() === game.toLowerCase() || t.toLowerCase() === `${game} clip`.toLowerCase()));
  const clipped = game ? `Clipped ${game} with ${APP_NAME}` : `Clipped with ${APP_NAME}`;
  return plain ? clipped : `${playEmoji(t)}${t} - ${clipped}`;
}

// The emoji Medal-style cards lead with: a fist for multi-kills, fire for aces and clutches.
function playEmoji(title) {
  const t = String(title || "");
  if (/\bace\b|penta|clutch|1v[2-5]/i.test(t)) return "🔥 ";
  if (/\b[2-4]k\b|double|triple|quadra|multi/i.test(t)) return "👊 ";
  return "";
}

const ICON_LINK = `<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><path d="M10 13a5 5 0 0 0 7.07 0l3-3a5 5 0 0 0-7.07-7.07l-1.5 1.5"/><path d="M14 11a5 5 0 0 0-7.07 0l-3 3a5 5 0 0 0 7.07 7.07l1.5-1.5"/></svg>`;
const ICON_DL = `<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><path d="M12 3v12m0 0-5-5m5 5 5-5M4 21h16"/></svg>`;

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

  // Done, and how much of the upload has arrived (0..1).
  async progress() {
    const m = this.meta();
    if (!m || Date.now() >= m.exp) return null;
    if (m.done) return { done: true, progress: 1 };
    const got = this.sql.exec("SELECT COALESCE(SUM(LENGTH(data)), 0) AS b FROM chunks").one().b;
    return { done: false, progress: m.size ? Math.min(got / m.size, 0.99) : 0 };
  }

  // One more view of the page (people, not link-preview bots). Returns the count.
  async view() {
    const m = this.meta();
    if (!m || !m.done || Date.now() >= m.exp) return 0;
    m.views = (m.views || 0) + 1;
    this.save(m);
    return m.views;
  }

  async info() {
    const m = this.meta();
    if (!m || (m.done && Date.now() >= m.exp)) return null;
    const { tokenHash, ...rest } = m;
    return rest;
  }

  async fetch(req) {
    const u = new URL(req.url), action = u.pathname.slice(1);
    const m = this.meta();
    if (!m || Date.now() >= m.exp) {
      if (action === "video" || action === "smallvideo" || action === "picture") return new Response("Not found", { status: 404 });
      return json({ error: "This clip doesn't exist (or has expired)." }, 404);
    }
    if (action === "video") return m.done ? this.video(req, m.size, "chunks") : new Response("Not found", { status: 404 });
    if (action === "smallvideo") return m.done && m.small ? this.video(req, m.small.size, "small") : new Response("Not found", { status: 404 });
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
    if (action === "small") return this.small(req, m, u.searchParams);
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

  // The embed copy: the clip again at 1280 wide and a small bitrate, like Medal's "social" video. Discord plays a
  // video that size right in the chat at full card width; the 100 MB full-quality copy it shows as a still picture.
  async small(req, m, q) {
    const data = new Uint8Array(await req.arrayBuffer());
    if (!data.length || data.length > SMALL_MAX) return json({ error: "Embed video too big." }, 413);
    if (String.fromCharCode(...data.subarray(4, 8)) !== "ftyp") return json({ error: "That isn't an MP4 video." }, 415);
    this.sql.exec("CREATE TABLE IF NOT EXISTS small (n INTEGER PRIMARY KEY, data BLOB NOT NULL)");
    this.ctx.storage.transactionSync(() => {
      this.sql.exec("DELETE FROM small");
      for (let i = 0, k = 0; i < data.length; i += CHUNK, k++)
        this.sql.exec("INSERT INTO small (n, data) VALUES (?, ?)", k, data.buffer.slice(data.byteOffset + i, data.byteOffset + Math.min(i + CHUNK, data.length)));
    });
    m.small = { size: data.length, width: clampInt(q.get("w"), 0, 3840), height: clampInt(q.get("h"), 0, 2160) };
    this.save(m);
    return json({ ok: true });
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

  video(req, size, table) {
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
        const row = sql.exec(`SELECT data FROM ${table} WHERE n=?`, k).toArray()[0];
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
<meta property="og:site_name" content="Vanta">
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
<meta name="theme-color" content="#8B5CF6">`;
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

function page(env, title, inner, status = 200, headTags = "", cache = null) {
  const html = `<!DOCTYPE html>
<html lang="en"><head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>${esc(title)} · ${APP_NAME}</title>${headTags}
<style>
  :root { color-scheme: dark; --bg: #07070B; --panel: #0F0F16; --card: #14141D; --line: rgba(255,255,255,.07); --text: #F4F4F8; --sub: #A0A0B2; --dim: #6E6E82; --acc: #8B5CF6; --acc2: #6366F1; }
  * { box-sizing: border-box; }
  body { margin: 0; min-height: 100vh; background: radial-gradient(1200px 600px at 70% -10%, rgba(139,92,246,.16), transparent 60%), var(--bg); color: var(--text); font: 15px/1.5 Inter, system-ui, "Segoe UI", sans-serif; }
  a { color: inherit; }
  header { height: 64px; padding: 0 28px; display: flex; align-items: center; justify-content: space-between; border-bottom: 1px solid var(--line); background: rgba(7,7,11,.7); backdrop-filter: blur(12px); position: sticky; top: 0; z-index: 5; }
  .brand { display: flex; align-items: center; gap: 10px; font-weight: 800; letter-spacing: -.02em; font-size: 18px; text-decoration: none; }
  .brand.big { font-size: 22px; }
  .mark { animation: glow 4.4s ease-in-out infinite; will-change: filter, transform; }
  @keyframes glow { 0%, 100% { filter: drop-shadow(0 0 4px rgba(139,92,246,.45)); transform: scale(1); } 50% { filter: drop-shadow(0 0 14px rgba(139,92,246,.95)); transform: scale(1.045); } }
  @media (prefers-reduced-motion: reduce) { .mark { animation: none; } }
  .who { color: var(--text); font-weight: 600; }
  .logo { width: 26px; height: 26px; border-radius: 8px; background: linear-gradient(135deg, var(--acc), var(--acc2)); box-shadow: 0 0 24px rgba(139,92,246,.5); position: relative; }
  .logo::after { content: ""; position: absolute; inset: 7px 8px 6px; background: var(--bg); clip-path: polygon(0 0, 100% 0, 50% 100%); }
  .btn { display: inline-flex; align-items: center; gap: 8px; height: 38px; padding: 0 16px; border-radius: 10px; border: 1px solid var(--line); background: var(--card); color: var(--text); font-weight: 600; font-size: 14px; line-height: 1; font-family: inherit; text-decoration: none; cursor: pointer; transition: background .15s, transform .15s, border-color .15s; }
  .btn:hover { background: #1C1C28; border-color: rgba(255,255,255,.14); transform: translateY(-1px); }
  .btn.primary { background: linear-gradient(135deg, var(--acc), var(--acc2)); border: 0; box-shadow: 0 8px 24px rgba(139,92,246,.35); }
  .btn.primary:hover { filter: brightness(1.08); }
  .wrap { width: min(1480px, calc(100% - 40px)); margin: 28px auto 60px; display: grid; grid-template-columns: minmax(0, 1fr) 340px; gap: 28px; }
  @media (max-width: 1000px) { .wrap { grid-template-columns: 1fr; } }
  .player { width: 100%; max-height: 78vh; background: #000; border-radius: 16px; overflow: hidden; border: 1px solid var(--line); box-shadow: 0 30px 80px rgba(0,0,0,.6); display: flex; align-items: center; justify-content: center; }
  .player { position: relative; }
  .player video { width: 100%; height: 100%; display: block; background: #000; }
  .made { position: absolute; top: 14px; left: 14px; display: flex; align-items: center; gap: 7px; padding: 6px 11px 6px 8px; border-radius: 999px; background: rgba(7,7,11,.62); backdrop-filter: blur(8px); border: 1px solid rgba(255,255,255,.1); color: #E4E4EE; font-size: 12.5px; font-weight: 600; text-decoration: none; opacity: .85; transition: opacity .2s, background .2s; }
  .made:hover { opacity: 1; background: rgba(139,92,246,.35); }
  .player:has(video:hover) .made { opacity: .35; }
  .wait { width: 100%; height: 100%; background: #000 center/cover; position: relative; }
  .wait::before { content: ""; position: absolute; inset: 0; background: rgba(7,7,11,.72); backdrop-filter: blur(6px); }
  .wait-in { position: absolute; inset: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 8px; color: var(--sub); }
  .wait-in b { color: var(--text); font-size: 18px; }
  .spin { width: 34px; height: 34px; border-radius: 50%; border: 3px solid rgba(255,255,255,.12); border-top-color: var(--acc); animation: spin .8s linear infinite; margin-bottom: 6px; }
  @keyframes spin { to { transform: rotate(360deg); } }
  .info { margin-top: 18px; }
  h1 { font-size: 26px; margin: 0 0 12px; line-height: 1.2; letter-spacing: -.02em; }
  .row { display: flex; justify-content: space-between; align-items: center; gap: 16px; flex-wrap: wrap; }
  .facts { display: flex; align-items: center; gap: 10px; color: var(--sub); font-size: 14px; flex-wrap: wrap; }
  .facts i { color: var(--dim); font-style: normal; }
  .chip { padding: 4px 10px; border-radius: 999px; background: rgba(139,92,246,.14); color: #C4B5FD; font-weight: 600; font-size: 13px; border: 1px solid rgba(139,92,246,.3); }
  .acts { display: flex; gap: 10px; }
  .card { background: var(--panel); border: 1px solid var(--line); border-radius: 16px; padding: 20px; margin-bottom: 16px; }
  .cta { background: linear-gradient(160deg, rgba(139,92,246,.18), rgba(99,102,241,.06) 60%), var(--panel); }
  .cta p { color: var(--sub); margin: 12px 0 16px; }
  .cta .btn { width: 100%; justify-content: center; height: 42px; }
  .tips h3 { margin: 0 0 10px; font-size: 14px; text-transform: uppercase; letter-spacing: .08em; color: var(--dim); }
  .tips ul { margin: 0; padding: 0; list-style: none; display: grid; gap: 10px; color: var(--sub); font-size: 14px; }
  .tips li::before { content: ""; display: inline-block; width: 6px; height: 6px; border-radius: 50%; background: var(--acc); margin-right: 10px; vertical-align: middle; }
  .note { width: min(560px, calc(100% - 40px)); margin: 18vh auto; color: var(--sub); text-align: center; }
  .note a { color: #C4B5FD; }
  .clip { width: min(1280px, calc(100% - 40px)); margin: 28px auto 48px; }
  .clip video { width: 100%; display: block; background: #000; border-radius: 16px; border: 1px solid var(--line); }
  .meta { display: flex; justify-content: space-between; align-items: center; gap: 16px; margin-top: 18px; }
  .dl { flex: none; text-decoration: none; padding: 9px 16px; border-radius: 10px; background: var(--card); border: 1px solid var(--line); }
</style></head>
<body><header><a class="brand" href="${APP_URL}"><img class="mark" src="${MARK}" alt="" width="26" height="26">${APP_NAME}</a><a class="btn primary" href="${APP_URL}">Get ${APP_NAME}</a></header>${inner}</body></html>`;
  return new Response(html, { status, headers: { "Content-Type": "text/html; charset=utf-8", "Cache-Control": cache || (status === 200 ? "public, max-age=300" : "no-store") } });
}

// A clip's address: https://<host>/clips/<name>-<id>, like Medal's (just /clips/<id> for a clip with no name).
function slug(title) {
  return String(title || "").normalize("NFKD").replace(/[\u0300-\u036f]/g, "").toLowerCase()
    .replace(/[^a-z0-9]+/g, "-").replace(/^-+|-+$/g, "").slice(0, 48).replace(/-+$/, "");
}
function clipUrl(env, id, title) { const s = slug(title); return `${base(env)}/clips/${s ? s + "-" : ""}${id}`; }

function base(env) { return (env.PUBLIC_URL || ORIGIN).replace(/\/$/, ""); }
function json(o, status = 200) { return new Response(JSON.stringify(o), { status, headers: { "Content-Type": "application/json", ...cors() } }); }
function cors() { return { "Access-Control-Allow-Origin": "*", "Access-Control-Allow-Methods": "GET, POST, PUT, DELETE, OPTIONS", "Access-Control-Allow-Headers": "Authorization, Content-Type" }; }
function esc(s) { return String(s).replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c])); }
function plural(n, word) { return `${n.toLocaleString("en-US")} ${word}${n === 1 ? "" : "s"}`; }
// The line under the card's title in Discord: who, what game, where, as what.
function describe(meta, title, who) {
  const bits = [meta.game, meta.map, meta.agent].filter(Boolean).join(" · ");
  return `${who ? `${who} · ` : ""}${bits || title}${meta.kills >= 2 ? ` · ${meta.kills >= 5 ? "Ace" : meta.kills + " kills"}` : ""} · Clipped with ${APP_NAME}`;
}
function clean(s, max) { return typeof s === "string" ? s.replace(/[\u0000-\u001f]/g, "").trim().slice(0, max) : ""; }
function clampInt(v, lo, hi) { v = Math.round(Number(v) || 0); return Math.max(lo, Math.min(hi, v)); }
function fileName(s) { return String(s).replace(/[\\/:*?"<>|]+/g, " ").trim().slice(0, 80) || "clip"; }
function ago(ms) {
  if (!ms) return null;
  const s = Math.max(0, (Date.now() - ms) / 1000);
  if (s < 60) return "just now";
  if (s < 3600) return `${Math.floor(s / 60)} min ago`;
  if (s < 86400) return `${Math.floor(s / 3600)} h ago`;
  return `${Math.floor(s / 86400)} d ago`;
}
function expiresIn(exp, long = false) {
  const d = Math.max(0, Math.ceil((exp - Date.now()) / 86400000));
  return long ? (d <= 1 ? "Link expires within a day" : `Link expires in ${d} days`) : (d <= 1 ? "expires today" : `expires in ${d} days`);
}
function fmtTime(s) { s = Math.round(s); return s >= 60 ? `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}` : `${s} s`; }
function randomId(n) { const b = crypto.getRandomValues(new Uint8Array(n)); return Array.from(b, x => ID_CHARS[x % ID_CHARS.length]).join(""); }
function randomHex(n) { return Array.from(crypto.getRandomValues(new Uint8Array(n)), x => x.toString(16).padStart(2, "0")).join(""); }
async function sha(s) { const d = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s)); return Array.from(new Uint8Array(d), x => x.toString(16).padStart(2, "0")).join(""); }
