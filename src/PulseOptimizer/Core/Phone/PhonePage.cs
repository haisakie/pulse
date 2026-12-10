namespace Pulse.Core.Phone;

/// <summary>The page your phone opens: Vanta's look, one file, no outside requests.</summary>
public static class PhonePage
{
    public const string Manifest = """
{"name":"Vanta","short_name":"Vanta","start_url":"/","display":"standalone","background_color":"#080916","theme_color":"#080916",
 "icons":[{"src":"/icon.png","sizes":"256x256","type":"image/png","purpose":"any"}]}
""";

    public const string Html = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover,user-scalable=no">
<meta name="theme-color" content="#080916">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-status-bar-style" content="black-translucent">
<meta name="apple-mobile-web-app-title" content="Vanta">
<meta name="referrer" content="no-referrer">
<link rel="manifest" href="/manifest.json">
<link rel="apple-touch-icon" href="/icon.png">
<title>Vanta</title>
<style>
:root{--bg:#080916;--text:#F4F5FB;--dim:#A3A8C6;--faint:#6F7596;--acc:#8E7BFF;--good:#3DDC97;--warn:#F5C451;--bad:#FF6B6B;--top:env(safe-area-inset-top);--bot:env(safe-area-inset-bottom)}
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent}
[hidden]{display:none!important}
html,body{margin:0;background:var(--bg);color:var(--text);font:15px/1.45 -apple-system,BlinkMacSystemFont,"SF Pro Text","Segoe UI",Inter,Roboto,sans-serif;-webkit-font-smoothing:antialiased;overscroll-behavior:none}
button{font:inherit;color:inherit;cursor:pointer}
.sky{position:fixed;inset:0;z-index:-1;overflow:hidden}
.sky i{position:absolute;border-radius:50%;filter:blur(64px)}
.sky i:nth-child(1){width:520px;height:520px;left:-220px;top:-240px;background:rgba(123,60,255,.55)}
.sky i:nth-child(2){width:620px;height:620px;right:-300px;bottom:-320px;background:rgba(46,59,255,.45)}
.sky i:nth-child(3){width:360px;height:360px;left:30%;top:42%;background:rgba(0,184,212,.14)}
.glass{background:linear-gradient(165deg,rgba(255,255,255,.13),rgba(255,255,255,.05));border:1px solid rgba(255,255,255,.12);
  box-shadow:inset 0 1px 0 rgba(255,255,255,.18),0 20px 50px -20px rgba(0,0,0,.7);backdrop-filter:blur(24px) saturate(160%);-webkit-backdrop-filter:blur(24px) saturate(160%)}
.view{padding:calc(var(--top) + 14px) 16px calc(var(--bot) + 104px);min-height:100vh}
header{display:flex;align-items:center;gap:10px}
header img{width:30px;height:30px;filter:drop-shadow(0 0 12px rgba(142,123,255,.8))}
header b{font-size:20px;font-weight:800;letter-spacing:-.02em}
.more{margin-left:auto;width:38px;height:38px;border-radius:50%;border:0;display:grid;place-items:center}
.more svg{width:20px;height:20px}
.dot{width:9px;height:9px;border-radius:50%;flex:none;background:var(--faint)}
.dot.on{background:var(--good);box-shadow:0 0 0 4px rgba(61,220,151,.18);animation:pulse 2s infinite}
.dot.warn{background:var(--warn)}
@keyframes pulse{50%{box-shadow:0 0 0 7px rgba(61,220,151,.06)}}
.hero{margin-top:16px;border-radius:28px;padding:18px 18px 20px}
.state{display:flex;align-items:center;gap:10px;font-size:13px;font-weight:650;color:var(--dim)}
.state .rec{margin-left:auto;display:none;align-items:center;gap:7px;padding:5px 10px;border-radius:999px;background:rgba(255,107,107,.16);color:#FFB3B3;font-weight:700;font-variant-numeric:tabular-nums}
.state .rec.on{display:flex}
.state .rec i{width:8px;height:8px;border-radius:50%;background:var(--bad)}
.game{font-size:28px;font-weight:800;letter-spacing:-.025em;margin:6px 0 2px;line-height:1.1}
.sub{color:var(--dim);font-size:13.5px}
.lens{display:flex;gap:8px;margin:18px 0 12px}
.len{flex:1;border:1px solid rgba(255,255,255,.14);background:rgba(255,255,255,.06);border-radius:14px;padding:10px 0;font-weight:700;font-size:14px;color:var(--dim)}
.len.on{background:rgba(142,123,255,.22);border-color:rgba(169,156,255,.8);color:#fff}
.big{width:100%;border:0;border-radius:24px;padding:24px 18px;font-size:22px;font-weight:800;letter-spacing:-.01em;color:#0A0718;
  background:linear-gradient(180deg,#EDE8FF,#B7A5FF);box-shadow:0 0 0 1px rgba(255,255,255,.3) inset,0 18px 44px -12px rgba(139,92,246,.95);display:flex;align-items:center;justify-content:center;gap:12px;transition:transform .12s,opacity .2s}
.big:active{transform:scale(.97)}
.big:disabled{opacity:.45}
.big svg{width:28px;height:28px;flex:none}
.big.done{background:linear-gradient(180deg,#D8FFEE,#7FEBBE)}
.tools{display:grid;grid-template-columns:repeat(3,1fr);gap:10px;margin-top:12px}
.tool{border-radius:18px;padding:14px 6px 12px;display:flex;flex-direction:column;align-items:center;gap:7px;font-size:12.5px;font-weight:650;border:1px solid rgba(255,255,255,.12)}
.tool:active{transform:scale(.97)}
.tool:disabled{opacity:.45}
.tool svg{width:22px;height:22px}
.tool.live{background:rgba(255,107,107,.18);border-color:rgba(255,107,107,.5)}
.hint{color:var(--faint);font-size:12.5px;text-align:center;margin-top:12px}
h2{margin:24px 4px 12px;font-size:17px;font-weight:750;letter-spacing:-.01em;display:flex;align-items:baseline;justify-content:space-between}
h2 small{font-size:12.5px;color:var(--faint);font-weight:500}
.latest{border-radius:22px;overflow:hidden;display:flex;gap:12px;align-items:center;padding:10px;cursor:pointer}
.latest img{width:112px;aspect-ratio:16/9;object-fit:cover;border-radius:13px;background:#11132a;flex:none}
.latest b{display:block;font-size:14.5px}
.latest span{font-size:12.5px;color:var(--dim)}
.chips{display:flex;gap:8px;overflow-x:auto;padding:2px 2px 6px;margin:0 -16px;padding-left:16px;scrollbar-width:none}
.chips::-webkit-scrollbar{display:none}
.chip{flex:none;border:1px solid rgba(255,255,255,.14);background:rgba(255,255,255,.06);border-radius:999px;padding:8px 14px;font-size:13px;font-weight:650;color:var(--dim)}
.chip.on{background:rgba(142,123,255,.22);border-color:rgba(169,156,255,.8);color:#fff}
.grid{display:grid;grid-template-columns:1fr 1fr;gap:12px;margin-top:10px}
.card{border-radius:18px;overflow:hidden;cursor:pointer;position:relative}
.card .pic{position:relative;aspect-ratio:16/9;background:#11132a}
.card img{width:100%;height:100%;object-fit:cover;display:block}
.card .ln{position:absolute;right:6px;bottom:6px;font-size:11px;font-weight:700;padding:2px 6px;border-radius:6px;background:rgba(8,9,22,.72)}
.card .st{position:absolute;left:6px;top:6px;font-size:13px;filter:drop-shadow(0 1px 2px rgba(0,0,0,.6))}
.card .t{padding:9px 10px 10px}
.card .t b{display:block;font-size:13.5px;font-weight:650;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.card .t span{font-size:11.5px;color:var(--dim);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;display:block}
.card.new{animation:pop .5s cubic-bezier(.2,1.4,.4,1)}
@keyframes pop{from{transform:scale(.85);opacity:0}}
.empty{padding:28px 16px;border-radius:20px;text-align:center;color:var(--dim);grid-column:1/-1}
nav.tabs{position:fixed;left:16px;right:16px;bottom:calc(var(--bot) + 12px);display:flex;gap:6px;padding:6px;border-radius:24px;z-index:4}
nav.tabs button{flex:1;border:0;background:none;border-radius:18px;padding:10px 0 8px;display:flex;flex-direction:column;align-items:center;gap:3px;font-size:11.5px;font-weight:700;color:var(--faint)}
nav.tabs button svg{width:22px;height:22px}
nav.tabs button.on{background:rgba(255,255,255,.1);color:#fff}
.sheet{position:fixed;inset:0;background:rgba(4,5,12,.72);backdrop-filter:blur(8px);-webkit-backdrop-filter:blur(8px);display:none;align-items:flex-end;z-index:6}
.sheet.on{display:flex}
.panel{width:100%;max-height:96vh;overflow:auto;border-radius:26px 26px 0 0;padding:12px 14px calc(var(--bot) + 18px);background:#10122a;border-top:1px solid rgba(255,255,255,.12);animation:up .28s cubic-bezier(.2,.9,.3,1)}
@keyframes up{from{transform:translateY(40%);opacity:.4}}
.panel video{width:100%;border-radius:16px;background:#000;display:block;max-height:58vh}
.ttl{display:flex;align-items:center;gap:8px;margin:12px 4px 2px}
.ttl h3{margin:0;font-size:18px;flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.icon{width:40px;height:40px;border-radius:12px;border:1px solid rgba(255,255,255,.14);background:rgba(255,255,255,.06);display:grid;place-items:center;flex:none}
.icon svg{width:19px;height:19px}
.icon.on{color:#FFD66B;border-color:rgba(255,214,107,.5);background:rgba(255,214,107,.12)}
.panel p{margin:0 4px 12px;color:var(--dim);font-size:13px}
.grab{width:40px;height:5px;border-radius:3px;background:rgba(255,255,255,.25);margin:0 auto 12px}
.row{display:flex;gap:10px}
.btn{flex:1;border-radius:16px;padding:13px 14px;font-weight:650;display:flex;align-items:center;justify-content:center;gap:8px;text-decoration:none;color:var(--text);border:1px solid rgba(255,255,255,.12)}
.btn svg{width:19px;height:19px;flex:none}
.btn:active{transform:scale(.98)}
.link{display:none;margin-top:10px;gap:8px}
.link.on{display:flex}
.link input{flex:1;min-width:0;border-radius:12px;border:1px solid rgba(255,255,255,.16);background:rgba(0,0,0,.3);color:var(--text);font:inherit;font-size:13px;padding:11px}
.toast{position:fixed;left:50%;top:calc(var(--top) + 12px);transform:translate(-50%,-30px);opacity:0;transition:.28s;padding:11px 18px;border-radius:16px;font-weight:700;z-index:9;white-space:nowrap;pointer-events:none}
.toast.on{transform:translate(-50%,0);opacity:1}
.pair{margin-top:34px;padding:26px 20px 22px;border-radius:26px;text-align:center}
.pair h1{font-size:25px;margin:10px 0 6px;letter-spacing:-.02em}
.pair p{color:var(--dim);margin:0 0 18px}
.code{display:flex;gap:8px;justify-content:center}
.code input{width:100%;max-width:260px;text-align:center;letter-spacing:.18em;font:800 24px/1 ui-monospace,SFMono-Regular,Menlo,monospace;text-transform:uppercase;padding:16px 10px;border-radius:16px;border:1px solid rgba(255,255,255,.2);background:rgba(0,0,0,.3);color:#fff}
.err{color:#FFB3B3;font-size:13px;min-height:1.4em;margin-top:10px}
.banner{margin-top:14px;border-radius:18px;padding:12px 14px;display:flex;gap:10px;align-items:center;font-size:13px;color:var(--dim)}
.banner b{color:var(--text)}
.banner button{margin-left:auto;border:0;background:none;color:var(--faint);font-size:20px;line-height:1}
.off{display:none;margin-top:10px;border-radius:14px;padding:10px 12px;font-size:12.5px;color:#FFE2A8;background:rgba(245,196,81,.12);border:1px solid rgba(245,196,81,.3)}
.off.on{display:block}
.menu .item{width:100%;border:0;background:none;text-align:left;padding:15px 6px;font-size:15.5px;font-weight:650;border-bottom:1px solid rgba(255,255,255,.07)}
.menu .item.red{color:#FF9B9B}
.pick{width:100%;border:2px dashed rgba(169,156,255,.55);background:rgba(142,123,255,.10);border-radius:24px;padding:26px 16px;display:flex;flex-direction:column;align-items:center;gap:8px;font-size:17px;font-weight:800}
.pick svg{width:34px;height:34px;color:#C9BEFF}
.pick small{font-size:12.5px;font-weight:500;color:var(--dim)}
.field{width:100%;border-radius:14px;border:1px solid rgba(255,255,255,.16);background:rgba(0,0,0,.28);color:var(--text);font:inherit;font-size:15px;padding:12px 14px;margin-top:10px}
.label{font-size:12.5px;font-weight:700;color:var(--faint);text-transform:uppercase;letter-spacing:.06em;margin:18px 2px 8px}
.queue{display:flex;flex-direction:column;gap:8px;margin-top:14px}
.qi{display:flex;gap:10px;align-items:center;border-radius:16px;padding:8px}
.qi .th{width:64px;height:40px;border-radius:9px;background:#11132a center/cover no-repeat;flex:none;display:grid;place-items:center;color:var(--faint)}
.qi .th svg{width:18px;height:18px}
.qi .in{flex:1;min-width:0}
.qi b{display:block;font-size:13px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.qi span{font-size:11.5px;color:var(--dim)}
.bar{height:4px;border-radius:2px;background:rgba(255,255,255,.1);margin-top:6px;overflow:hidden}
.bar i{display:block;height:100%;width:0;background:linear-gradient(90deg,#B7A5FF,#6FE3F5);transition:width .2s}
.qi.ok span{color:var(--good)}
.qi.bad span{color:#FFB3B3}
details.how{border-radius:18px;padding:0 14px;margin-top:10px}
details.how summary{list-style:none;padding:14px 0;font-weight:700;display:flex;align-items:center;gap:10px;cursor:pointer}
details.how summary::-webkit-details-marker{display:none}
details.how summary::after{content:"+";margin-left:auto;color:var(--faint);font-size:20px;font-weight:500}
details.how[open] summary::after{content:"\2013"}
details.how ol{margin:0 0 14px;padding-left:20px;color:var(--dim);font-size:13.5px}
details.how li{margin:4px 0}
details.how p{color:var(--faint);font-size:12.5px;margin:0 0 14px}
@keyframes spin{to{transform:rotate(360deg)}}
.spin{width:22px;height:22px;border-radius:50%;border:3px solid rgba(10,7,24,.25);border-top-color:#0A0718;animation:spin .8s linear infinite}
</style>
</head>
<body>
<div class="sky"><i></i><i></i><i></i></div>

<!-- Pairing -->
<section class="view" id="pairView" hidden>
  <header><img src="/icon.png" alt=""><b>Vanta</b></header>
  <div class="pair glass">
    <img src="/icon.png" alt="" width="58" height="58" style="display:inline-block">
    <h1>Pair this phone</h1>
    <p>In Vanta on your PC, open <b>Clips</b>, then <b>Phone</b>. Scan the code with your camera, or type the code shown under it.</p>
    <div class="code"><input id="codeIn" inputmode="text" autocomplete="one-time-code" autocapitalize="characters" spellcheck="false" maxlength="9" placeholder="XXXX-XXXX"></div>
    <button class="big" id="pairBtn" style="margin-top:14px;font-size:18px;padding:18px">Pair</button>
    <div class="err" id="pairErr"></div>
  </div>
</section>

<!-- Remote -->
<section class="view" id="remoteView" hidden>
  <header><img src="/icon.png" alt=""><b>Vanta</b><button class="more glass" id="moreBtn" aria-label="More"><svg viewBox="0 0 24 24" fill="currentColor"><circle cx="5" cy="12" r="2"/><circle cx="12" cy="12" r="2"/><circle cx="19" cy="12" r="2"/></svg></button></header>
  <div class="hero glass">
    <div class="state"><i class="dot" id="dot"></i><span id="stateText">Connecting…</span><span class="rec" id="rec"><i></i><span id="recTime">0:00</span></span></div>
    <div class="game" id="gameName">Vanta</div>
    <div class="sub" id="gameSub">&nbsp;</div>
    <div class="lens" id="lens"></div>
    <button class="big" id="save"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M4 7h11v10H4zM15 10.5 20 8v8l-5-2.5"/></svg><span id="saveText">Save clip</span></button>
    <div class="tools">
      <button class="tool glass" id="shot"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M4 8h3l2-3h6l2 3h3v11H4z"/><circle cx="12" cy="13" r="3.5"/></svg>Screenshot</button>
      <button class="tool glass" id="mark"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M7 4h10v16l-5-3.5L7 20z"/></svg>Bookmark</button>
      <button class="tool glass" id="record"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="8"/><circle cx="12" cy="12" r="3.5" fill="currentColor"/></svg><span id="recLabel">Record</span></button>
    </div>
    <div class="off" id="offNote"></div>
    <div class="hint" id="hint"></div>
  </div>
  <div class="banner glass" id="homeTip" hidden><span>Tap <b>Share</b>, then <b>Add to Home Screen</b> to open Vanta like an app.</span><button id="homeTipX" aria-label="Close">×</button></div>
  <h2>Last clip</h2>
  <div id="latest"></div>
</section>

<!-- Import: console captures from this phone -->
<section class="view" id="importView" hidden>
  <header><img src="/icon.png" alt=""><b>Import</b></header>
  <p class="sub" style="margin:10px 2px 0">Bring your console's clips and screenshots into Vanta: pick them on this phone and they land in your library on the PC, filed under your console.</p>
  <div class="label">From</div>
  <div class="chips" id="consoles"></div>
  <input class="field" id="gameIn" placeholder="Game (optional), like Fortnite" autocomplete="off" maxlength="40">
  <div style="margin-top:14px"><button class="pick" id="pickBtn"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 16V4m0 0-4.5 4.5M12 4l4.5 4.5M5 14v4a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-4"/></svg>Choose clips and screenshots<small>Videos go to your clips, pictures to your Screenshots folder</small></button></div>
  <input type="file" id="files" accept="video/*,image/*" multiple hidden>
  <div class="queue" id="queue"></div>
  <div class="label">Getting captures onto this phone</div>
  <details class="how glass"><summary>PlayStation 5</summary><ol>
    <li>On the PS5: Settings › Captures and Broadcasts › Captures, turn on Auto-Upload.</li>
    <li>In the PlayStation App: Library › Captures, open one and tap Download.</li>
    <li>Come back here and choose it.</li></ol>
    <p>The app gets videos up to 3 minutes at 1080p, and keeps them for 14 days.</p></details>
  <details class="how glass"><summary>Xbox</summary><ol>
    <li>On the Xbox: Settings › Preferences › Capture &amp; share, set Automatically upload on.</li>
    <li>In the Xbox app: My Library › Captures, open one and tap Save.</li>
    <li>Come back here and choose it.</li></ol></details>
  <details class="how glass"><summary>Nintendo Switch</summary><ol>
    <li>On the Switch: HOME Menu › Album, pick a capture, then Posting and Editing › Send to Smart Device.</li>
    <li>Scan the code on the Switch with this phone and save what it sends (up to 10 screenshots or one video at a time).</li>
    <li>The phone joins the Switch's own Wi-Fi for that: switch back to your home Wi-Fi, then choose them here.</li></ol>
    <p>On Switch 2, captures you upload to the Nintendo Switch App can be saved from the app too.</p></details>
</section>

<!-- Clips -->
<section class="view" id="clipsView" hidden>
  <header><img src="/icon.png" alt=""><b>Your clips</b><span style="margin-left:auto;color:var(--faint);font-size:13px" id="count"></span></header>
  <div class="chips" id="filters" style="margin-top:14px"></div>
  <div class="grid" id="grid"></div>
</section>

<nav class="tabs glass" id="tabs" hidden>
  <button id="tabRemote" class="on"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="8.5"/><circle cx="12" cy="12" r="3.5" fill="currentColor"/></svg>Remote</button>
  <button id="tabImport"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 15V3m0 0-4 4m4-4 4 4M4 13v5a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-5"/></svg>Import</button>
  <button id="tabClips"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3.5" y="4" width="7" height="7" rx="2"/><rect x="13.5" y="4" width="7" height="7" rx="2"/><rect x="3.5" y="14" width="7" height="7" rx="2"/><rect x="13.5" y="14" width="7" height="7" rx="2"/></svg>Clips</button>
</nav>

<!-- A clip -->
<div class="sheet" id="sheet">
  <div class="panel">
    <div class="grab"></div>
    <video id="vid" controls playsinline preload="metadata"></video>
    <div class="ttl"><h3 id="vt"></h3>
      <button class="icon" id="ren" aria-label="Rename"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M4 20h4L19 9l-4-4L4 16z"/></svg></button>
      <button class="icon" id="fav" aria-label="Favorite"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linejoin="round"><path d="m12 3.5 2.6 5.4 5.9.8-4.3 4.1 1 5.8L12 16.9l-5.2 2.7 1-5.8L3.5 9.7l5.9-.8z"/></svg></button>
    </div>
    <p id="vs"></p>
    <div class="row">
      <a class="btn glass" id="dl"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 4v11m0 0-4.5-4.5M12 15l4.5-4.5M5 20h14"/></svg>Download</a>
      <button class="btn glass" id="mk"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1"/></svg><span id="mkText">Get link</span></button>
    </div>
    <div class="link" id="link"><input id="url" readonly><button class="btn glass" id="cp" style="flex:none;padding:11px 16px">Copy</button></div>
  </div>
</div>

<!-- More -->
<div class="sheet" id="menu">
  <div class="panel menu">
    <div class="grab"></div>
    <div style="padding:2px 6px 8px;color:var(--faint);font-size:13px" id="menuInfo"></div>
    <button class="item" id="mRefresh">Refresh</button>
    <button class="item red" id="mForget">Unpair this phone</button>
    <button class="item" id="mClose" style="border:0;color:var(--faint)">Close</button>
  </div>
</div>
<div class="toast glass" id="toast"></div>

<script>
(() => {
  const $ = id => document.getElementById(id);
  const store = { get: k => { try { return localStorage.getItem(k); } catch (e) { return null; } }, set: (k, v) => { try { v == null ? localStorage.removeItem(k) : localStorage.setItem(k, v); } catch (e) { } } };
  let key = store.get('vk') || '';
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const vib = n => { try { navigator.vibrate && navigator.vibrate(n); } catch (e) { } };
  let toastT;
  const toast = t => { const el = $('toast'); el.textContent = t; el.classList.add('on'); clearTimeout(toastT); toastT = setTimeout(() => el.classList.remove('on'), 2200); };
  const ago = iso => { const s = (Date.now() - new Date(iso)) / 1000; if (s < 60) return 'just now'; if (s < 3600) return Math.floor(s / 60) + ' min ago'; if (s < 86400) return Math.floor(s / 3600) + ' h ago'; return new Date(iso).toLocaleDateString(undefined, { month: 'short', day: 'numeric' }); };
  const clock = s => { s = Math.max(0, Math.round(s || 0)); const h = Math.floor(s / 3600), m = Math.floor(s % 3600 / 60), x = String(s % 60).padStart(2, '0'); return h ? h + ':' + String(m).padStart(2, '0') + ':' + x : m + ':' + x; };
  const mb = b => b > 1e9 ? (b / 1e9).toFixed(1) + ' GB' : Math.max(1, Math.round(b / 1e6)) + ' MB';
  const q = id => `id=${encodeURIComponent(id)}&k=${encodeURIComponent(key)}`;

  async function api(path, method = 'GET') {
    const r = await fetch(path, { method, headers: key ? { 'X-Vanta-Key': key } : {}, cache: 'no-store' });
    if (r.status === 401) { signedOut(); throw new Error('pair'); }
    return r.json();
  }

  // ───── Pairing ─────
  function show(view) {
    for (const v of ['pairView', 'remoteView', 'importView', 'clipsView']) $(v).hidden = v !== view;
    $('tabImport').classList.toggle('on', view === 'importView');
    if (view !== 'pairView') store.set('tab', view);
    $('tabs').hidden = view === 'pairView';
    $('tabRemote').classList.toggle('on', view === 'remoteView');
    $('tabClips').classList.toggle('on', view === 'clipsView');
    window.scrollTo(0, 0);
  }
  function signedOut() { key = ''; store.set('vk', null); stopEvents(); show('pairView'); }
  async function pair(code) {
    $('pairErr').textContent = '';
    $('pairBtn').disabled = true;
    try {
      const r = await fetch('/api/pair?code=' + encodeURIComponent(code), { method: 'POST', cache: 'no-store' });
      const j = await r.json();
      if (r.ok && j.key) { key = j.key; store.set('vk', key); vib(20); start(); toast('Paired with your PC'); return; }
      $('pairErr').textContent = r.status === 429 ? 'Too many tries. Wait a minute, then try again.' : 'That code didn’t work. Codes change after 10 minutes or once a phone pairs: check the one in Vanta now.';
    } catch (e) { $('pairErr').textContent = 'Can’t reach your PC. Is this phone on the same Wi-Fi?'; }
    finally { $('pairBtn').disabled = false; }
  }
  $('codeIn').addEventListener('input', e => {
    let v = e.target.value.toUpperCase().replace(/[^A-Z0-9]/g, '').slice(0, 8);
    if (v.length > 4) v = v.slice(0, 4) + '-' + v.slice(4);
    e.target.value = v;
    if (v.length === 9) pair(v);
  });
  $('pairBtn').onclick = () => pair($('codeIn').value);

  // ───── Live status ─────
  let st = {}, sessionAt = 0, len = +(store.get('len') || 0);
  function paint(s) {
    st = s || {};
    $('stateText').textContent = st.text || '';
    $('dot').className = 'dot' + (st.recording ? ' on' : st.problem ? ' warn' : '');
    $('gameName').textContent = st.recording ? (st.game || 'Desktop') : st.enabled ? 'Ready' : 'Clips is off';
    $('gameSub').textContent = st.recording ? `The last ${clock(st.replay)} is ready to save` : st.problem || (st.enabled ? 'Recording starts when you play' : 'Turn on Clips in Vanta on your PC');
    const L = st.lengths || [];
    if (!L.includes(len)) len = L[L.length - 1] || 0;
    $('lens').innerHTML = L.map(n => `<button class="len${n === len ? ' on' : ''}" data-n="${n}">${n < 60 ? n + 's' : clock(n)}</button>`).join('');
    $('save').disabled = !st.recording;
    $('shot').disabled = $('mark').disabled = $('record').disabled = !st.recording;
    $('hint').textContent = st.hotkey ? `Same as ${st.hotkey} on your PC` : '';
    $('offNote').className = 'off' + (st.enabled ? '' : ' on');
    $('offNote').textContent = st.enabled ? '' : 'Clips is turned off on your PC. Turn it on in Vanta, and this remote works right away.';
    sessionAt = st.session ? Date.now() - (st.sessionSeconds || 0) * 1000 : 0;
    $('rec').classList.toggle('on', !!st.session);
    $('record').classList.toggle('live', !!st.session);
    $('recLabel').textContent = st.session ? 'Stop' : 'Record';
    tick();
  }
  function tick() { if (sessionAt) $('recTime').textContent = clock((Date.now() - sessionAt) / 1000); }
  setInterval(tick, 1000);
  $('lens').onclick = e => { const b = e.target.closest('.len'); if (!b) return; len = +b.dataset.n; store.set('len', String(len)); vib(8); paint(st); };

  let es, retry;
  function startEvents() {
    stopEvents();
    if (!window.EventSource) { setInterval(() => !document.hidden && api('/api/status').then(paint).catch(() => { }), 3000); return; }
    es = new EventSource('/api/events?k=' + encodeURIComponent(key));
    es.addEventListener('status', e => { try { paint(JSON.parse(e.data)); } catch (x) { } });
    es.addEventListener('clips', () => list(true));
    es.onerror = () => {
      $('stateText').textContent = 'Reconnecting…'; $('dot').className = 'dot warn';
      // A closed stream after the PC said "not paired": check once.
      clearTimeout(retry); retry = setTimeout(() => api('/api/status').then(paint).catch(() => { }), 2500);
    };
  }
  function stopEvents() { if (es) { es.close(); es = null; } }
  document.addEventListener('visibilitychange', () => { if (!document.hidden && key) { if (!es || es.readyState === 2) startEvents(); list(); } });

  // ───── Remote ─────
  let busy = false;
  $('save').onclick = async () => {
    if (busy) return; busy = true; vib(30);
    const b = $('save'), t = $('saveText');
    t.textContent = 'Saving…';
    try {
      const r = await api('/api/save?s=' + (len || 0), 'POST');
      if (r.ok) { b.classList.add('done'); t.textContent = 'Saved'; vib([20, 40, 20]); savedHere = r.id; setTimeout(() => list(true), 700); }
      else { t.textContent = 'Nothing to save yet'; }
    } catch (e) { t.textContent = 'Can’t reach your PC'; }
    setTimeout(() => { b.classList.remove('done'); t.textContent = 'Save clip'; busy = false; }, 1600);
  };
  const action = (id, path, ok, no) => $(id).onclick = async () => {
    vib(15);
    try { const r = await api(path, 'POST'); toast(r.ok ? (typeof ok === 'function' ? ok(r) : ok) : no); } catch (e) { toast('Can’t reach your PC'); }
  };
  action('shot', '/api/shot', 'Screenshot saved on your PC', 'Nothing to capture yet');
  action('mark', '/api/mark', 'Bookmarked', 'Nothing is recording');
  action('record', '/api/record', r => r.recording ? 'Recording started' : 'Recording saved', 'Nothing is recording');

  // ───── Clips ─────
  let clips = [], filter = 'all', savedHere = null, known = null;
  const cardHtml = (c, fresh) => `
    <div class="card glass${fresh ? ' new' : ''}" data-id="${esc(c.id)}">
      <div class="pic"><img loading="lazy" src="/api/thumb?${q(c.id)}" alt="" onerror="this.style.opacity=0"><span class="ln">${clock(c.seconds)}</span>${c.fav ? '<span class="st">⭐</span>' : ''}</div>
      <div class="t"><b>${esc(c.title)}</b><span>${esc(c.game || 'Desktop')} · ${ago(c.made)}</span></div>
    </div>`;
  async function list(fromEvent) {
    try {
      const next = await api('/api/clips');
      const fresh = known ? next.filter(c => !known.has(c.id)) : [];
      if (fromEvent && fresh.length && !fresh.some(c => c.id === savedHere)) toast(fresh.length === 1 ? 'New clip saved' : fresh.length + ' new clips');
      known = new Set(next.map(c => c.id));
      clips = next;
      render(new Set(fresh.map(c => c.id)));
    } catch (e) { }
  }
  function render(fresh = new Set()) {
    const games = [...new Set(clips.map(c => c.game).filter(Boolean))].slice(0, 12);
    const fs = [['all', 'All'], ['fav', 'Favorites'], ...games.map(g => ['g:' + g, g])];
    if (!fs.some(f => f[0] === filter)) filter = 'all';
    $('filters').innerHTML = fs.map(([v, l]) => `<button class="chip${v === filter ? ' on' : ''}" data-f="${esc(v)}">${esc(l)}</button>`).join('');
    const shown = clips.filter(c => filter === 'all' || (filter === 'fav' ? c.fav : 'g:' + c.game === filter));
    $('count').textContent = clips.length ? clips.length + (clips.length === 1 ? ' clip' : ' clips') : '';
    $('grid').innerHTML = shown.length ? shown.slice(0, 150).map(c => cardHtml(c, fresh.has(c.id))).join('')
      : `<div class="empty glass">${filter === 'fav' ? 'No favorites yet. Tap the star on a clip.' : 'No clips yet. Save one and it shows up here.'}</div>`;
    const top = clips[0];
    $('latest').innerHTML = top ? `<div class="latest glass" data-id="${esc(top.id)}"><img src="/api/thumb?${q(top.id)}" alt="" onerror="this.style.opacity=0"><div><b>${esc(top.title)}</b><span>${esc(top.game || 'Desktop')} · ${clock(top.seconds)} · ${ago(top.made)}</span></div></div>`
      : '<div class="empty glass">Your newest clip shows here.</div>';
  }
  $('filters').onclick = e => { const b = e.target.closest('.chip'); if (!b) return; filter = b.dataset.f; vib(8); render(); };

  // ───── One clip ─────
  let open = null;
  function openClip(id) {
    const c = clips.find(x => x.id === id); if (!c) return;
    open = c;
    $('vid').src = `/api/video?${q(c.id)}`;
    $('vt').textContent = c.title;
    $('vs').textContent = `${c.game || 'Desktop'} · ${clock(c.seconds)} · ${mb(c.size)} · ${ago(c.made)}`;
    $('fav').classList.toggle('on', !!c.fav);
    $('dl').href = `/api/video?${q(c.id)}&dl=1`; $('dl').setAttribute('download', '');
    $('link').classList.remove('on'); $('mkText').textContent = 'Get link';
    $('sheet').classList.add('on');
  }
  document.body.addEventListener('click', e => { const c = e.target.closest('.card,.latest'); if (c && c.dataset.id) openClip(c.dataset.id); });
  function closeSheet(id) { if (id === 'sheet') { $('vid').pause(); $('vid').removeAttribute('src'); $('vid').load(); } $(id).classList.remove('on'); }
  for (const id of ['sheet', 'menu']) $(id).addEventListener('click', e => { if (e.target === $(id)) closeSheet(id); });
  $('fav').onclick = async () => {
    if (!open) return; const on = !open.fav; vib(10);
    try { await api(`/api/fav?id=${encodeURIComponent(open.id)}&on=${on ? 1 : 0}`, 'POST'); open.fav = on; $('fav').classList.toggle('on', on); render(); } catch (e) { }
  };
  $('ren').onclick = async () => {
    if (!open) return;
    const name = prompt('Name this clip', open.title);
    if (name == null) return;
    try { await api(`/api/rename?id=${encodeURIComponent(open.id)}&name=${encodeURIComponent(name.trim())}`, 'POST'); open.title = name.trim() || open.title; $('vt').textContent = open.title; list(); } catch (e) { }
  };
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

  // ───── Tabs and menu ─────
  $('tabRemote').onclick = () => show('remoteView');
  $('tabClips').onclick = () => { show('clipsView'); list(); };
  $('tabImport').onclick = () => show('importView');

  // ───── Import ─────
  const CONSOLES = ['PlayStation 5', 'Xbox', 'Nintendo Switch 2', 'Nintendo Switch', 'Other'];
  let fromConsole = store.get('console') || 'PlayStation 5';
  function paintConsoles() {
    $('consoles').innerHTML = CONSOLES.map(c => `<button class="chip${c === fromConsole ? ' on' : ''}" data-c="${esc(c)}">${esc(c)}</button>`).join('');
  }
  paintConsoles();
  $('consoles').onclick = e => { const b = e.target.closest('.chip'); if (!b) return; fromConsole = b.dataset.c; store.set('console', fromConsole); vib(8); paintConsoles(); };
  $('gameIn').value = store.get('game') || '';
  $('gameIn').oninput = () => store.set('game', $('gameIn').value.trim());
  $('pickBtn').onclick = () => $('files').click();
  const jobs = [];
  let sending = false;
  $('files').onchange = () => {
    const files = [...$('files').files];
    $('files').value = '';
    for (const f of files) {
      const row = document.createElement('div');
      row.className = 'qi glass';
      const isImg = f.type.startsWith('image/');
      const th = document.createElement('div');
      th.className = 'th';
      if (isImg) th.style.backgroundImage = `url(${URL.createObjectURL(f)})`;
      else th.innerHTML = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M4 7h11v10H4zM15 10.5 20 8v8l-5-2.5"/></svg>';
      row.appendChild(th);
      const inner = document.createElement('div');
      inner.className = 'in';
      inner.innerHTML = `<b>${esc(f.name)}</b><span>${mb(f.size)} · waiting</span><div class="bar"><i></i></div>`;
      row.appendChild(inner);
      $('queue').prepend(row);
      jobs.push({ f, row });
    }
    send();
  };
  // One at a time, so a phone on Wi-Fi isn't splitting its speed (and the order stays the phone's).
  async function send() {
    if (sending) return;
    sending = true;
    while (jobs.length) {
      const { f, row } = jobs.shift();
      const label = row.querySelector('span'), bar = row.querySelector('.bar i');
      const game = ($('gameIn').value || '').trim() || (fromConsole === 'Other' ? 'Console' : fromConsole);
      const name = f.name || (f.type.startsWith('image/') ? 'picture.jpg' : 'video.mp4');
      const url = `/api/import?name=${encodeURIComponent(name)}&game=${encodeURIComponent(game)}&t=${f.lastModified || ''}`;
      try {
        const r = await new Promise((ok, no) => {
          const x = new XMLHttpRequest();
          x.open('POST', url);
          x.setRequestHeader('X-Vanta-Key', key);
          x.upload.onprogress = e => { if (e.lengthComputable) { const p = e.loaded / e.total; bar.style.width = (p * 100).toFixed(1) + '%'; label.textContent = `${mb(f.size)} · ${Math.round(p * 100)}%`; } };
          x.onload = () => { let j = {}; try { j = JSON.parse(x.responseText); } catch (e) { } if (x.status === 401) { signedOut(); } x.status === 200 ? ok(j) : no(new Error(j.error || 'Couldn’t import it')); };
          x.onerror = () => no(new Error('Can’t reach your PC'));
          x.send(f);
        });
        row.classList.add('ok');
        bar.style.width = '100%';
        label.textContent = r.kind === 'image' ? `Saved to Screenshots · ${game}` : `In your clips · ${game}`;
        vib(15);
      } catch (e) {
        row.classList.add('bad');
        label.textContent = e.message;
      }
    }
    sending = false;
    list();
  }
  $('moreBtn').onclick = () => { $('menuInfo').textContent = 'Connected to Vanta at ' + location.host; $('menu').classList.add('on'); };
  $('mClose').onclick = () => closeSheet('menu');
  $('mRefresh').onclick = () => { closeSheet('menu'); startEvents(); list(); };
  $('mForget').onclick = async () => {
    if (!confirm('Unpair this phone? You can pair it again any time with the code in Vanta.')) return;
    try { await api('/api/forget', 'POST'); } catch (e) { }
    closeSheet('menu'); signedOut();
  };
  const ios = /iP(hone|ad|od)/.test(navigator.userAgent), standalone = navigator.standalone || matchMedia('(display-mode: standalone)').matches;
  if (ios && !standalone && !store.get('tipDone')) $('homeTip').hidden = false;
  $('homeTipX').onclick = () => { $('homeTip').hidden = true; store.set('tipDone', '1'); };

  function start() { const t = store.get('tab'); show(['remoteView', 'importView', 'clipsView'].includes(t) ? t : 'remoteView'); startEvents(); list(); }

  const m = location.hash.match(/p=([A-Za-z0-9-]+)/);
  if (m) { history.replaceState(null, '', '/'); if (!key) { show('pairView'); $('codeIn').value = m[1].slice(0, 4) + '-' + m[1].slice(4, 8); pair(m[1]); return; } }
  if (key) start(); else show('pairView');
})();
</script>
</body>
</html>
""";
}
