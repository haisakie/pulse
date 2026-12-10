namespace Pulse.Core.Phone;

/// <summary>The page your phone opens: Vanta's look, one file, no outside requests.</summary>
public static class PhonePage
{
    public const string Manifest = """
{"name":"Vanta","short_name":"Vanta","start_url":"/","display":"standalone","background_color":"#080916","theme_color":"#080916",
 "icons":[{"src":"/icon.png","sizes":"256x256","type":"image/png"}]}
""";

    public const string Html = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover">
<meta name="theme-color" content="#080916">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-status-bar-style" content="black-translucent">
<meta name="referrer" content="no-referrer">
<link rel="manifest" href="/manifest.json">
<link rel="apple-touch-icon" href="/icon.png">
<title>Vanta</title>
<style>
:root{--bg:#080916;--text:#F4F5FB;--dim:#A3A8C6;--faint:#6F7596;--acc:#8E7BFF;--acc2:#6FE3F5;--good:#3DDC97;--warn:#F5C451;--bad:#FF6B6B}
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent}
html,body{margin:0;background:var(--bg);color:var(--text);font:15px/1.45 -apple-system,BlinkMacSystemFont,"Segoe UI",Inter,Roboto,sans-serif;-webkit-font-smoothing:antialiased}
body{min-height:100vh;padding:calc(env(safe-area-inset-top) + 14px) 16px calc(env(safe-area-inset-bottom) + 28px)}
.sky{position:fixed;inset:0;z-index:-1;overflow:hidden}
.sky i{position:absolute;border-radius:50%;filter:blur(60px)}
.sky i:nth-child(1){width:520px;height:520px;left:-220px;top:-240px;background:rgba(123,60,255,.55)}
.sky i:nth-child(2){width:620px;height:620px;right:-300px;bottom:-320px;background:rgba(46,59,255,.45)}
.sky i:nth-child(3){width:360px;height:360px;left:30%;top:40%;background:rgba(0,184,212,.14)}
.glass{background:linear-gradient(165deg,rgba(255,255,255,.13),rgba(255,255,255,.05));border:1px solid rgba(255,255,255,.12);
  box-shadow:inset 0 1px 0 rgba(255,255,255,.18),0 20px 50px -20px rgba(0,0,0,.7);backdrop-filter:blur(24px) saturate(160%);-webkit-backdrop-filter:blur(24px) saturate(160%)}
header{display:flex;align-items:center;gap:10px}
header img{width:30px;height:30px;filter:drop-shadow(0 0 12px rgba(142,123,255,.8))}
header b{font-size:20px;font-weight:800;letter-spacing:-.02em}
.pill{margin-left:auto;display:flex;align-items:center;gap:8px;padding:7px 12px;border-radius:999px;font-size:12.5px;font-weight:600;max-width:62%}
.pill span{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.dot{width:8px;height:8px;border-radius:50%;flex:none;background:var(--faint)}
.dot.on{background:var(--good);box-shadow:0 0 0 4px rgba(61,220,151,.18)}
.dot.warn{background:var(--warn)}
.save{margin-top:18px;border-radius:28px;padding:20px;display:grid;gap:14px}
.big{width:100%;border:0;border-radius:22px;padding:22px 18px;font:inherit;font-size:21px;font-weight:800;letter-spacing:-.01em;color:#0A0718;
  background:linear-gradient(180deg,#EDE8FF,#B7A5FF);box-shadow:0 0 0 1px rgba(255,255,255,.3) inset,0 18px 44px -12px rgba(139,92,246,.95);display:flex;align-items:center;justify-content:center;gap:12px;transition:transform .12s}
.big:active{transform:scale(.97)}
.big:disabled{opacity:.5}
.big small{display:block;font-size:13px;font-weight:600;opacity:.65;margin-top:2px}
.row{display:flex;gap:10px}
.btn{flex:1;border-radius:16px;padding:13px 14px;font:inherit;font-weight:650;color:var(--text);display:flex;align-items:center;justify-content:center;gap:8px;text-decoration:none}
.btn:active{transform:scale(.98)}
.btn svg{width:20px;height:20px;flex:none}
.big svg{width:28px;height:28px;flex:none}
.hint{color:var(--faint);font-size:12.5px;text-align:center}
h2{margin:26px 4px 12px;font-size:17px;font-weight:750;letter-spacing:-.01em;display:flex;align-items:baseline;justify-content:space-between}
h2 small{font-size:12.5px;color:var(--faint);font-weight:500}
.grid{display:grid;grid-template-columns:1fr 1fr;gap:12px}
.card{border-radius:18px;overflow:hidden;cursor:pointer}
.card .pic{position:relative;aspect-ratio:16/9;background:#11132a}
.card img{width:100%;height:100%;object-fit:cover;display:block}
.card .len{position:absolute;right:6px;bottom:6px;font-size:11px;font-weight:700;padding:2px 6px;border-radius:6px;background:rgba(8,9,22,.72)}
.card .t{padding:9px 10px 10px}
.card .t b{display:block;font-size:13.5px;font-weight:650;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.card .t span{font-size:11.5px;color:var(--dim);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;display:block}
.empty{padding:28px 16px;border-radius:20px;text-align:center;color:var(--dim)}
.sheet{position:fixed;inset:0;background:rgba(4,5,12,.72);backdrop-filter:blur(8px);-webkit-backdrop-filter:blur(8px);display:none;align-items:flex-end;z-index:5}
.sheet.on{display:flex}
.panel{width:100%;border-radius:26px 26px 0 0;padding:14px 14px calc(env(safe-area-inset-bottom) + 18px);background:#10122a;border-top:1px solid rgba(255,255,255,.12)}
.panel video{width:100%;border-radius:16px;background:#000;display:block;max-height:60vh}
.panel h3{margin:12px 4px 2px;font-size:17px}
.panel p{margin:0 4px 12px;color:var(--dim);font-size:13px}
.grab{width:40px;height:5px;border-radius:3px;background:rgba(255,255,255,.25);margin:0 auto 12px}
.link{display:none;margin-top:10px;gap:8px}
.link.on{display:flex}
.link input{flex:1;min-width:0;border-radius:12px;border:1px solid rgba(255,255,255,.16);background:rgba(0,0,0,.3);color:var(--text);font:inherit;font-size:13px;padding:11px}
.toast{position:fixed;left:50%;bottom:calc(env(safe-area-inset-bottom) + 22px);transform:translate(-50%,40px);opacity:0;transition:.25s;padding:12px 18px;border-radius:16px;font-weight:650;z-index:9;white-space:nowrap}
.toast.on{transform:translate(-50%,0);opacity:1}
.pair{margin-top:40px;padding:26px 20px;border-radius:24px;text-align:center}
.pair h1{font-size:24px;margin:8px 0 6px;letter-spacing:-.02em}
.pair p{color:var(--dim);margin:0}
@keyframes spin{to{transform:rotate(360deg)}}
.spin{width:20px;height:20px;border-radius:50%;border:3px solid rgba(10,7,24,.25);border-top-color:#0A0718;animation:spin .8s linear infinite}
</style>
</head>
<body>
<div class="sky"><i></i><i></i><i></i></div>
<header><img src="/icon.png" alt=""><b>Vanta</b><div class="pill glass" id="pill"><i class="dot" id="dot"></i><span id="state">Connecting…</span></div></header>

<main id="app" hidden>
  <section class="save glass">
    <button class="big" id="save"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M4 7h11v10H4zM15 10.5 20 8v8l-5-2.5"/></svg><span><span id="saveText">Save clip</span><small id="saveSub">the last 60 seconds</small></span></button>
    <div class="row">
      <button class="btn glass" id="shot"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M4 8h3l2-3h6l2 3h3v11H4z"/><circle cx="12" cy="13" r="3.5"/></svg>Screenshot</button>
      <button class="btn glass" id="reload"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M20 11a8 8 0 1 0-2.3 5.7M20 5v6h-6"/></svg>Refresh</button>
    </div>
    <div class="hint" id="hint">Same as pressing the clip hotkey on your PC.</div>
  </section>
  <h2>Your clips <small id="count"></small></h2>
  <div class="grid" id="grid"></div>
</main>

<section class="pair glass" id="pair" hidden>
  <img src="/icon.png" alt="" width="56" height="56" style="display:inline-block">
  <h1>Pair this phone</h1>
  <p>On your PC, open Vanta, go to Clips, then Phone, and scan the code with this phone's camera.</p>
</section>

<div class="sheet" id="sheet">
  <div class="panel">
    <div class="grab"></div>
    <video id="vid" controls playsinline preload="metadata"></video>
    <h3 id="vt"></h3>
    <p id="vs"></p>
    <div class="row">
      <a class="btn glass" id="dl"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 4v11m0 0-4.5-4.5M12 15l4.5-4.5M5 20h14"/></svg>Download</a>
      <button class="btn glass" id="mk"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1"/></svg><span id="mkText">Get link</span></button>
    </div>
    <div class="link" id="link"><input id="url" readonly><button class="btn glass" id="cp" style="flex:none;padding:11px 16px">Copy</button></div>
  </div>
</div>
<div class="toast glass" id="toast"></div>

<script>
(() => {
  const $ = id => document.getElementById(id);
  let key = '';
  try {
    const m = location.hash.match(/k=([A-Za-z0-9_-]+)/);
    if (m) { localStorage.setItem('vk', m[1]); history.replaceState(null, '', '/'); }
    key = localStorage.getItem('vk') || '';
  } catch (e) { const m = location.hash.match(/k=([A-Za-z0-9_-]+)/); key = m ? m[1] : ''; }

  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
  const api = async (path, method = 'GET') => {
    const r = await fetch(path, { method, headers: { 'X-Vanta-Key': key }, cache: 'no-store' });
    if (r.status === 401) { paired(false); throw new Error('pair'); }
    return r.json();
  };
  const q = id => `id=${encodeURIComponent(id)}&k=${encodeURIComponent(key)}`;
  function paired(ok) { $('app').hidden = !ok; $('pair').hidden = ok; if (!ok) { $('state').textContent = 'Not paired'; $('dot').className = 'dot warn'; } }
  let toastT;
  function toast(t) { const el = $('toast'); el.textContent = t; el.classList.add('on'); clearTimeout(toastT); toastT = setTimeout(() => el.classList.remove('on'), 2200); }
  function ago(iso) {
    const s = (Date.now() - new Date(iso)) / 1000;
    if (s < 60) return 'just now'; if (s < 3600) return Math.floor(s / 60) + ' min ago';
    if (s < 86400) return Math.floor(s / 3600) + ' h ago';
    return new Date(iso).toLocaleDateString(undefined, { month: 'short', day: 'numeric' });
  }
  const len = s => { s = Math.round(s || 0); return Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0'); };
  const mb = b => b > 1e9 ? (b / 1e9).toFixed(1) + ' GB' : Math.max(1, Math.round(b / 1e6)) + ' MB';

  let canSave = false;
  async function status() {
    try {
      const s = await api('/api/status');
      paired(true);
      $('state').textContent = s.text; $('dot').className = 'dot' + (s.recording ? ' on' : s.problem ? ' warn' : '');
      canSave = !!s.recording;
      $('save').disabled = !canSave && !busy;
      $('saveSub').textContent = canSave ? `the last ${s.replay} seconds` : (s.enabled ? 'when the replay is running' : 'turn on Clips in Vanta first');
      $('hint').textContent = s.hotkey ? `Same as pressing ${s.hotkey} on your PC.` : '';
    } catch (e) { if (e.message !== 'pair') { $('state').textContent = 'Can’t reach your PC'; $('dot').className = 'dot warn'; } }
  }
  let clips = [];
  async function list() {
    try {
      clips = await api('/api/clips');
      $('count').textContent = clips.length ? clips.length + (clips.length === 1 ? ' clip' : ' clips') : '';
      $('grid').innerHTML = clips.length ? clips.slice(0, 120).map(c => `
        <div class="card glass" data-id="${esc(c.id)}">
          <div class="pic"><img loading="lazy" src="/api/thumb?${q(c.id)}" alt="" onerror="this.style.opacity=0"><span class="len">${len(c.seconds)}</span></div>
          <div class="t"><b>${esc(c.title)}</b><span>${esc(c.game || 'Desktop')} · ${ago(c.made)}</span></div>
        </div>`).join('') : '<div class="empty glass" style="grid-column:1/-1">No clips yet. Save one and it shows up here.</div>';
    } catch (e) { }
  }
  let busy = false;
  $('save').onclick = async () => {
    if (busy) return; busy = true; navigator.vibrate?.(25);
    const t = $('saveText').textContent; $('saveText').textContent = 'Saving…';
    try { const r = await api('/api/save', 'POST'); toast(r.ok ? 'Clip saved' : 'Nothing to save yet'); if (r.ok) setTimeout(list, 900); }
    catch (e) { toast('Couldn’t reach your PC'); }
    finally { busy = false; $('saveText').textContent = t; }
  };
  $('shot').onclick = async () => {
    navigator.vibrate?.(15);
    try { const r = await api('/api/shot', 'POST'); toast(r.ok ? 'Screenshot saved on your PC' : 'Nothing to capture yet'); } catch (e) { toast('Couldn’t reach your PC'); }
  };
  $('reload').onclick = () => { status(); list(); };
  let open = null;
  $('grid').onclick = e => {
    const card = e.target.closest('.card'); if (!card) return;
    const c = clips.find(x => x.id === card.dataset.id); if (!c) return;
    open = c;
    $('vid').src = `/api/video?${q(c.id)}`;
    $('vt').textContent = c.title; $('vs').textContent = `${c.game || 'Desktop'} · ${len(c.seconds)} · ${mb(c.size)} · ${ago(c.made)}`;
    $('dl').href = `/api/video?${q(c.id)}&dl=1`; $('dl').setAttribute('download', '');
    $('link').classList.remove('on'); $('mkText').textContent = 'Get link';
    $('sheet').classList.add('on');
    $('vid').play?.().catch(() => {});
  };
  $('sheet').onclick = e => { if (e.target === $('sheet')) { $('vid').pause(); $('vid').removeAttribute('src'); $('vid').load(); $('sheet').classList.remove('on'); } };
  $('mk').onclick = async () => {
    if (!open) return;
    $('mkText').textContent = 'Uploading…';
    try {
      const r = await api(`/api/link?id=${encodeURIComponent(open.id)}`, 'POST');
      if (r.url) { $('url').value = r.url; $('link').classList.add('on'); $('mkText').textContent = 'Link ready'; }
      else { $('mkText').textContent = 'Get link'; toast(r.error || 'Couldn’t make a link'); }
    } catch (e) { $('mkText').textContent = 'Get link'; toast('Couldn’t make a link'); }
  };
  $('cp').onclick = async () => {
    const u = $('url'); u.select(); u.setSelectionRange(0, 9999);
    let ok = false;
    try { if (navigator.clipboard && window.isSecureContext) { await navigator.clipboard.writeText(u.value); ok = true; } } catch (e) { }
    if (!ok) try { ok = document.execCommand('copy'); } catch (e) { }
    toast(ok ? 'Link copied' : 'Press and hold the link to copy it');
  };
  if (!key) { paired(false); return; }
  status(); list();
  setInterval(() => { if (!document.hidden) status(); }, 3000);
  setInterval(() => { if (!document.hidden && !$('sheet').classList.contains('on')) list(); }, 15000);
  document.addEventListener('visibilitychange', () => { if (!document.hidden) { status(); list(); } });
})();
</script>
</body>
</html>
""";
}
