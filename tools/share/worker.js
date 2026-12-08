// FSA Companion's shared flight page (Cloudflare Worker + D1).
//
// A pilot who presses Share flight gets one link, /f/<id>. It shows the flight they are flying NOW and nothing else:
// each new flight replaces the last, and nothing is listed anywhere, so only people given the link see it.
//
//   POST /api/start            -> { id, key }     a new link (the app keeps both; the key is never shown)
//   POST /api/update/<id>      X-Key: <key>       the flight's state, about every 5 to 20 seconds
//   GET  /api/flight/<id>      -> { state, track, age }
//   GET  /f/<id>               -> the page
//
// Table: flights(id TEXT PRIMARY KEY, key_hash TEXT, state TEXT, track TEXT, updated INTEGER)

const TEXT = ["flight", "type", "dep", "depName", "arr", "arrName", "where", "airline"];
const NUM = ["lat", "lon", "alt", "gs", "hdg", "vs", "toGo", "total", "depLat", "depLon", "arrLat", "arrLon", "cruise"];
const FLAG = ["ground", "flown", "ended", "stopped"];
const MAX_TRACK = 1500;

const json = (o, status = 200) => new Response(JSON.stringify(o), {
  status, headers: { "content-type": "application/json; charset=utf-8", "cache-control": "no-store", "access-control-allow-origin": "*" },
});

async function sha(s) {
  const d = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s));
  return [...new Uint8Array(d)].map(b => b.toString(16).padStart(2, "0")).join("");
}

function random(n, alphabet) {
  const a = new Uint8Array(n);
  crypto.getRandomValues(a);
  return [...a].map(b => alphabet[b % alphabet.length]).join("");
}

function clean(body) {
  const s = {};
  for (const k of TEXT) if (typeof body[k] === "string") s[k] = body[k].replace(/[<>\u0000-\u001f]/g, " ").trim().slice(0, 160);
  for (const k of NUM) if (typeof body[k] === "number" && isFinite(body[k])) s[k] = Math.round(body[k] * 10000) / 10000;
  for (const k of FLAG) s[k] = body[k] === true;
  if (!(Math.abs(s.lat) <= 90 && Math.abs(s.lon) <= 180)) { delete s.lat; delete s.lon; }
  return s;
}

export default {
  async fetch(req, env) {
    const url = new URL(req.url);
    const p = url.pathname;
    try {
      if (req.method === "POST" && p === "/api/start") {
        const id = random(10, "abcdefghjkmnpqrstuvwxyz23456789");
        const key = random(40, "abcdefghijklmnopqrstuvwxyz0123456789");
        await env.DB.prepare("INSERT INTO flights (id, key_hash, state, track, updated) VALUES (?, ?, '', '[]', 0)").bind(id, await sha(key)).run();
        // links nobody has used for 60 days are forgotten
        await env.DB.prepare("DELETE FROM flights WHERE updated < ? AND updated > 0").bind(Date.now() - 60 * 86400000).run();
        return json({ id, key });
      }
      let m = p.match(/^\/api\/update\/([a-z0-9]{10})$/);
      if (req.method === "POST" && m) {
        const text = await req.text();
        if (text.length > 4000) return json({ error: "too big" }, 413);
        const row = await env.DB.prepare("SELECT key_hash, state, track, updated FROM flights WHERE id = ?").bind(m[1]).first();
        if (!row || row.key_hash !== await sha(req.headers.get("x-key") || "")) return json({ error: "unknown" }, 403);
        if (Date.now() - row.updated < 1500) return json({ ok: true, skipped: true });
        const body = JSON.parse(text);
        const s = clean(body);
        let track = [];
        if (body.fresh !== true) { try { track = JSON.parse(row.track) || []; } catch { track = []; } }
        if (s.lat !== undefined) {
          const last = track[track.length - 1];
          const moved = !last || Math.abs(last[0] - s.lat) > 0.0003 || Math.abs(last[1] - s.lon) > 0.0003;
          if (moved) track.push([Math.round(s.lat * 100000) / 100000, Math.round(s.lon * 100000) / 100000]);
          if (track.length > MAX_TRACK) track = track.filter((_, i) => i >= 1000 || i % 2 === 0);   // the older part thins out
        }
        await env.DB.prepare("UPDATE flights SET state = ?, track = ?, updated = ? WHERE id = ?").bind(JSON.stringify(s), JSON.stringify(track), Date.now(), m[1]).run();
        return json({ ok: true });
      }
      m = p.match(/^\/api\/flight\/([a-z0-9]{10})$/);
      if (req.method === "GET" && m) {
        const row = await env.DB.prepare("SELECT state, track, updated FROM flights WHERE id = ?").bind(m[1]).first();
        if (!row) return json({ error: "unknown" }, 404);
        let state = null, track = [];
        try { state = row.state ? JSON.parse(row.state) : null; track = JSON.parse(row.track) || []; } catch { }
        return json({ state, track, age: row.updated ? Math.round((Date.now() - row.updated) / 1000) : null });
      }
      if (req.method === "GET" && /^\/f\/[a-z0-9]{10}$/.test(p))
        return new Response(PAGE, { headers: { "content-type": "text/html; charset=utf-8", "cache-control": "public, max-age=60", "referrer-policy": "no-referrer", "x-robots-tag": "noindex" } });
      if (req.method === "GET" && p === "/")
        return new Response("<!doctype html><html lang=en><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><title>FSA Companion shared flights</title><body style='font:1.1rem system-ui;max-width:40rem;margin:3rem auto;padding:0 1rem'><h1>FSA Companion shared flights</h1><p>A pilot flying a flight simulator flight with FSA Companion can share a link to it. Open the link they gave you to follow their flight.</p>", { headers: { "content-type": "text/html; charset=utf-8" } });
      return new Response("Not found", { status: 404 });
    } catch (e) {
      return json({ error: "server" }, 500);
    }
  },
};

const PAGE = `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex">
<title>Shared flight</title>
<link rel="stylesheet" href="https://unpkg.com/leaflet@1.9.4/dist/leaflet.css" crossorigin="">
<style>
:root { --bg:#0b1522; --panel:#132235; --line:#27405e; --text:#f2f6fb; --soft:#b9c7d8; --accent:#ffc857; --ok:#7be0a4; }
* { box-sizing:border-box; }
html { font-size:112.5%; }
body { margin:0; background:var(--bg); color:var(--text); font-family:system-ui,-apple-system,"Segoe UI",Roboto,sans-serif; line-height:1.5; }
a { color:var(--accent); }
.skip { position:absolute; left:-999rem; }
.skip:focus { left:1rem; top:1rem; background:var(--accent); color:#000; padding:.5rem 1rem; z-index:2000; border-radius:.4rem; }
header { padding:1.2rem 1.2rem .4rem; max-width:72rem; margin:0 auto; }
.kicker { color:var(--accent); font-size:.8rem; letter-spacing:.14em; text-transform:uppercase; margin:0; }
h1 { font-size:clamp(1.5rem,4.5vw,2.5rem); line-height:1.15; margin:.2rem 0 .5rem; }
#status { font-size:clamp(1.1rem,2.6vw,1.4rem); margin:0; color:var(--text); }
#stale { color:var(--accent); margin:.4rem 0 0; }
main { max-width:72rem; margin:0 auto; padding:.6rem 1.2rem 2rem; display:grid; gap:1rem; grid-template-columns:1fr; }
@media (min-width:60rem) { main { grid-template-columns:minmax(19rem,24rem) 1fr; align-items:start; } .maparea { grid-row:1 / span 3; grid-column:2; position:sticky; top:1rem; } }
section { min-width:0; overflow-wrap:anywhere; background:var(--panel); border:1px solid var(--line); border-radius:.8rem; padding:1rem 1.1rem; }
h2 { font-size:1rem; margin:0 0 .5rem; color:var(--accent); letter-spacing:.04em; }
p { margin:.3rem 0; }
dl { margin:0; display:grid; grid-template-columns:auto 1fr; gap:.3rem 1rem; }
dt { color:var(--soft); }
dd { margin:0; font-weight:600; font-variant-numeric:tabular-nums; }
.route { display:flex; align-items:baseline; justify-content:space-between; gap:.6rem; font-weight:700; font-size:1.5rem; letter-spacing:.04em; }
.route small { display:block; font-size:.75rem; font-weight:400; color:var(--soft); letter-spacing:0; max-width:11rem; }
.route .to { text-align:right; }
.bar { position:relative; height:.6rem; background:#0a1220; border:1px solid var(--line); border-radius:1rem; margin:.7rem 0 .3rem; }
.bar i { position:absolute; inset:0 auto 0 0; background:linear-gradient(90deg,#3d7dd8,var(--accent)); border-radius:1rem; width:0; transition:width 1s linear; }
.bar b { position:absolute; top:50%; translate:-50% -50%; font-size:1.2rem; left:0; transition:left 1s linear; }
#map { height:min(70vh,36rem); min-height:20rem; border-radius:.6rem; background:#0a1220; }
.mapbar { display:flex; gap:.6rem; align-items:center; justify-content:space-between; flex-wrap:wrap; margin-bottom:.6rem; }
button { font:inherit; color:#000; background:var(--accent); border:0; border-radius:.5rem; padding:.45rem .9rem; font-weight:600; cursor:pointer; }
button[aria-pressed="false"] { background:transparent; color:var(--text); outline:1px solid var(--line); }
button:focus-visible, a:focus-visible { outline:3px solid #fff; outline-offset:2px; }
.plane { filter:drop-shadow(0 1px 3px #000); transition:transform .9s linear; }
.lbl { background:#0b1522; color:#fff; border:1px solid var(--accent); border-radius:.3rem; padding:0 .3rem; font-weight:700; font-size:.8rem; white-space:nowrap; }
figure { margin:0 0 .8rem; }
figure img { display:block; width:100%; max-height:14rem; object-fit:cover; border-radius:.5rem; border:1px solid var(--line); }
figcaption { color:var(--soft); font-size:.8rem; margin-top:.3rem; }
footer { max-width:72rem; margin:0 auto; padding:0 1.2rem 2rem; color:var(--soft); font-size:.85rem; }
@media (prefers-reduced-motion:reduce) { .bar i, .bar b, .plane { transition:none; } }
</style>
</head>
<body>
<a class="skip" href="#details">Skip to flight details</a>
<header>
  <p class="kicker">Live flight simulator flight</p>
  <h1 id="title">Shared flight</h1>
  <p id="status" role="status" aria-live="polite">Loading the flight.</p>
  <p id="stale" hidden></p>
</header>
<main>
  <section aria-labelledby="h-where">
    <h2 id="h-where">Where the aircraft is</h2>
    <p id="where">Not known yet.</p>
    <div class="route" aria-hidden="true"><span><span id="r-dep"></span><small id="r-depn"></small></span><span class="to"><span id="r-arr"></span><small id="r-arrn"></small></span></div>
    <div class="bar" aria-hidden="true"><i id="bar"></i><b id="barp">&#9992;</b></div>
    <p id="progress"></p>
  </section>
  <section id="details" aria-labelledby="h-details" tabindex="-1">
    <h2 id="h-details">Flight details</h2>
    <figure id="photo" hidden><img id="photo-img" alt="" loading="lazy"><figcaption id="photo-cap"></figcaption></figure>
    <dl>
      <dt>Flight</dt><dd id="d-flight">-</dd>
      <dt>From</dt><dd id="d-from">-</dd>
      <dt>To</dt><dd id="d-to">-</dd>
      <dt>Aircraft</dt><dd id="d-type">-</dd>
      <dt>Altitude</dt><dd id="d-alt">-</dd>
      <dt>Speed</dt><dd id="d-gs">-</dd>
      <dt>Heading</dt><dd id="d-hdg">-</dd>
      <dt>Distance to go</dt><dd id="d-togo">-</dd>
      <dt>Time to go</dt><dd id="d-time">-</dd>
      <dt>Expected to land</dt><dd id="d-eta">-</dd>
      <dt>Last update</dt><dd id="d-age">-</dd>
    </dl>
  </section>
  <section class="maparea" aria-labelledby="h-map">
    <div class="mapbar">
      <h2 id="h-map" style="margin:0">Map</h2>
      <button id="follow" type="button" aria-pressed="true">Follow the aircraft</button>
    </div>
    <p class="skip" style="position:absolute">The map shows the same position and route as the text on this page. It zooms in to the airport when the aircraft lands and taxis.</p>
    <div id="map" role="group" aria-label="Map of the flight. Everything it shows is also in the text on this page."></div>
  </section>
</main>
<footer>
  <p>This is a flight in a flight simulator, not a real aircraft. Shared by the pilot from FSA Companion; only people with this link can see it. Map data &copy; OpenStreetMap contributors.</p>
</footer>
<script src="https://unpkg.com/leaflet@1.9.4/dist/leaflet.js" crossorigin=""></script>
<script>
(function () {
  var id = location.pathname.split("/").pop();
  var $ = function (x) { return document.getElementById(x); };
  var set = function (x, t) { var e = $(x); if (e.textContent !== t) e.textContent = t; };
  var nf = new Intl.NumberFormat("en-GB");
  var last = null, lastAt = 0, age = null, lastStatus = "", follow = true, timer = null;

  // ---- words ----
  var COMPASS = ["north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west"];
  function compass(d) { return COMPASS[Math.round(((d % 360) + 360) % 360 / 45) % 8]; }
  function hm(min) { min = Math.max(0, Math.round(min)); var h = Math.floor(min / 60), m = min % 60; return h === 0 ? m + " minute" + (m === 1 ? "" : "s") : h + " hour" + (h === 1 ? "" : "s") + (m ? " " + m + " minute" + (m === 1 ? "" : "s") : ""); }
  function ft(a) { return a >= 18000 ? "flight level " + Math.round(a / 100) + " (" + nf.format(Math.round(a / 100) * 100) + " feet)" : nf.format(Math.round(a / 100) * 100) + " feet"; }
  function cap(t) { return t.charAt(0).toUpperCase() + t.slice(1); }
  function place(code, name) { return name ? name + " (" + code + ")" : code; }
  function ago(s) { return s < 10 ? "just now" : s < 90 ? Math.round(s / 5) * 5 + " seconds ago" : hm(s / 60) + " ago"; }

  // a photo of the aircraft type, from Wikipedia (looked up once per type; nothing is shown when none is found)
  var photoFor = null;
  function photo(type) {
    type = (type || "").replace(/\s*\([^)]*\)\s*$/, "").trim();
    if (type === photoFor) return;
    photoFor = type;
    $("photo").hidden = true;
    if (!type) return;
    var u = "https://en.wikipedia.org/w/api.php?action=query&generator=search&gsrlimit=1&prop=pageimages|info&inprop=url&piprop=thumbnail&pithumbsize=640&format=json&origin=*&gsrsearch=" + encodeURIComponent(type + " aircraft");
    fetch(u).then(function (r) { return r.json(); }).then(function (d) {
      var pages = d && d.query && d.query.pages, pg = pages && pages[Object.keys(pages)[0]];
      if (!pg || !pg.thumbnail || photoFor !== type) return;
      var img = $("photo-img");
      img.src = pg.thumbnail.source;
      img.alt = "Photo of a real " + pg.title + ", the type of aircraft on this flight.";
      $("photo-cap").innerHTML = "";
      $("photo-cap").appendChild(document.createTextNode("A real " + pg.title + ". Photo from "));
      var a = document.createElement("a"); a.href = pg.fullurl || "https://en.wikipedia.org/"; a.textContent = "Wikipedia"; a.rel = "noopener"; a.target = "_blank";
      $("photo-cap").appendChild(a);
      $("photo-cap").appendChild(document.createTextNode("; the flight itself is in a simulator."));
      $("photo").hidden = false;
    }).catch(function () { });
  }

  function statusOf(s) {
    var arr = place(s.arr, s.arrName), dep = place(s.dep, s.depName);
    if (s.stopped) return "The pilot has stopped sharing this flight.";
    if (s.ended) return s.flown ? "The flight has ended. It landed at " + arr + "." : "The flight has ended.";
    if (s.ground) {
      if (s.flown) return s.gs > 40 ? "Landing: on the runway at " + arr + "." : s.gs > 2 ? "Landed, taxiing to the gate at " + arr + "." : "Landed and stopped at " + arr + ".";
      return s.gs > 40 ? "Taking off from " + dep + "." : s.gs > 2 ? "Taxiing out at " + dep + "." : "At the gate at " + dep + ", getting ready to leave for " + arr + ".";
    }
    if (s.toGo !== undefined && s.toGo < 12 && s.vs < 200) return "On final approach to " + arr + ".";
    if (s.vs > 500) return "Climbing out of " + dep + ", bound for " + arr + ".";
    if (s.vs < -500) return s.toGo < 200 ? "Descending towards " + arr + "." : "Descending.";
    return "Cruising, on the way to " + arr + ".";
  }

  function render(s) {
    var arr = place(s.arr, s.arrName), dep = place(s.dep, s.depName);
    var name = (s.flight && s.flight !== "CHARTER" ? "Flight " + s.flight : "Charter flight") + ": " + (s.depName || s.dep) + " to " + (s.arrName || s.arr);
    set("title", name);
    document.title = name + (s.ended || s.stopped ? "" : " (live)");
    var st = statusOf(s);
    if (st !== lastStatus) { lastStatus = st; set("status", st); }   // the only part a screen reader is told about by itself
    var live = !s.ended && !s.stopped;
    var w = "";
    if (s.where) w = s.where.charAt(0).toUpperCase() + s.where.slice(1);
    if (live && !s.ground) w += (w ? ", at " : "At ") + ft(s.alt) + ", " + nf.format(Math.round(s.gs)) + " knots over the ground, heading " + compass(s.hdg);
    else if (live && s.gs > 2) w += (w ? ", moving at " : "Moving at ") + Math.round(s.gs) + " knots";
    set("where", w ? w + "." : "Not known yet.");
    set("d-flight", s.flight && s.flight !== "CHARTER" ? s.flight + (s.airline ? ", " + s.airline : "") : "Charter" + (s.airline ? ", " + s.airline : ""));
    set("d-from", dep); set("d-to", arr); set("d-type", s.type || "-");
    photo(s.type);
    set("d-alt", s.ground ? "On the ground" : cap(ft(s.alt)) + (s.vs > 300 ? ", climbing" : s.vs < -300 ? ", descending" : ", level"));
    set("d-gs", nf.format(Math.round(s.gs)) + " knots (" + nf.format(Math.round(s.gs * 1.852)) + " km/h)");
    set("d-hdg", s.gs > 2 ? Math.round(s.hdg) + " degrees, " + compass(s.hdg) : "-");
    var done = s.ended || (s.flown && s.ground);
    set("d-togo", done ? "Arrived" : s.toGo === undefined ? "-" : nf.format(Math.round(s.toGo)) + " nautical miles (" + nf.format(Math.round(s.toGo * 1.852)) + " km)");
    var mins = !done && !s.ground && s.gs > 80 && s.toGo !== undefined ? s.toGo / s.gs * 60 + 4 : null;
    set("d-time", done ? "Arrived" : mins === null ? "Not known until airborne" : "About " + hm(mins));
    if (mins !== null) {
      var t = new Date(Date.now() + mins * 60000);
      set("d-eta", "About " + t.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }) + " your time (" + String(t.getUTCHours()).padStart(2, "0") + ":" + String(t.getUTCMinutes()).padStart(2, "0") + " UTC)");
    } else set("d-eta", done ? "Arrived" : "Not known until airborne");
    var pct = done ? 100 : s.total > 0 && s.toGo !== undefined ? Math.max(0, Math.min(100, Math.round((1 - s.toGo / s.total) * 100))) : 0;
    $("bar").style.width = pct + "%"; $("barp").style.left = pct + "%";
    set("progress", done ? "The flight has arrived." : s.total > 0 ? pct + " percent of the way, " + nf.format(Math.round(s.total)) + " nautical miles in all." : "");
    set("r-dep", s.dep || ""); set("r-arr", s.arr || ""); set("r-depn", s.depName || ""); set("r-arrn", s.arrName || "");
  }

  function renderAge() {
    if (age === null) return;
    var a = age + Math.round((Date.now() - lastAt) / 1000);
    set("d-age", ago(a));
    var s = last, stale = $("stale");
    var t = s && !s.ended && !s.stopped && a > 150 ? "No update for " + hm(a / 60) + ". The pilot may have paused the simulator or lost the connection; the figures below are the last ones received." : "";
    if (a > 43200 && s && !s.ended) t = "This flight was last heard from " + hm(a / 60) + " ago. The pilot is probably not flying right now.";
    if (stale.textContent !== t) { stale.textContent = t; stale.hidden = !t; }
  }

  // ---- map ----
  var viewed = false, map = null, plane = null, trackLine = null, routeLine = null, depM = null, arrM = null, shown = null, routeKey = "";
  function initMap() {
    if (map || !window.L) return;
    map = L.map("map", { worldCopyJump: true, zoomSnap: 1 }).setView([30, 0], 2);
    L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", { maxZoom: 18, attribution: "&copy; OpenStreetMap" }).addTo(map);
    map.on("dragstart zoomstart", function (e) { if (e.originalEvent || e.type === "dragstart") setFollow(false); });
    map.getContainer().addEventListener("wheel", function () { setFollow(false); }, { passive: true });
    // the page's layout settles after the map is made (the photo loads, the window is resized): the map is told
    if (window.ResizeObserver) new ResizeObserver(function () { map.invalidateSize(); }).observe(map.getContainer());
  }
  function setFollow(on) { follow = on; $("follow").setAttribute("aria-pressed", on ? "true" : "false"); if (on && last) view(last, true); }
  $("follow").addEventListener("click", function () { setFollow(!follow); });

  function gc(a, b, n) {   // points along the great circle
    var r = Math.PI / 180, f1 = a[0] * r, l1 = a[1] * r, f2 = b[0] * r, l2 = b[1] * r;
    var d = 2 * Math.asin(Math.sqrt(Math.pow(Math.sin((f2 - f1) / 2), 2) + Math.cos(f1) * Math.cos(f2) * Math.pow(Math.sin((l2 - l1) / 2), 2)));
    if (!d) return [a, b];
    var out = [], prev = null;
    for (var i = 0; i <= n; i++) {
      var f = i / n, A = Math.sin((1 - f) * d) / Math.sin(d), B = Math.sin(f * d) / Math.sin(d);
      var x = A * Math.cos(f1) * Math.cos(l1) + B * Math.cos(f2) * Math.cos(l2), y = A * Math.cos(f1) * Math.sin(l1) + B * Math.cos(f2) * Math.sin(l2), z = A * Math.sin(f1) + B * Math.sin(f2);
      var lat = Math.atan2(z, Math.sqrt(x * x + y * y)) / r, lon = Math.atan2(y, x) / r;
      if (prev !== null) { while (lon - prev > 180) lon -= 360; while (lon - prev < -180) lon += 360; }
      prev = lon; out.push([lat, lon]);
    }
    return out;
  }
  function unwrap(pts) { var prev = null; return pts.map(function (p) { var lon = p[1]; if (prev !== null) { while (lon - prev > 180) lon -= 360; while (lon - prev < -180) lon += 360; } prev = lon; return [p[0], lon]; }); }
  function zoomFor(s) {
    if (s.ground) return 15;                                   // the airport: runways, taxiways, stands
    var near = Math.min(s.toGo === undefined ? 999 : s.toGo, s.total > 0 && s.toGo !== undefined ? Math.abs(s.total - s.toGo) : 999);
    return near < 6 ? 13 : near < 20 ? 11 : near < 60 ? 9 : s.total > 2500 ? 5 : 7;
  }
  function view(s, force) {
    if (!map || s.lat === undefined) return;
    var z = zoomFor(s), pos = shown || [s.lat, s.lon];
    if (!viewed) { viewed = true; map.setView(pos, z, { animate: false }); }   // the first look: straight there
    else if (force || Math.abs(map.getZoom() - z) >= 0.5) map.flyTo(pos, z, { duration: 1.2 }); else map.panTo(pos, { animate: true, duration: 0.9 });
  }
  function drawMap(s, track) {
    initMap();
    if (!map || s.lat === undefined) return;
    var key = [s.depLat, s.depLon, s.arrLat, s.arrLon].join();
    if (key !== routeKey && s.depLat !== undefined && s.arrLat !== undefined) {
      routeKey = key;
      [routeLine, depM, arrM].forEach(function (x) { if (x) x.remove(); });
      var pts = gc([s.depLat, s.depLon], [s.arrLat, s.arrLon], 64);
      // the planned route: a dark dashed line on a white casing, so it shows on any part of the map
      routeLine = L.layerGroup([L.polyline(pts, { color: "#ffffff", weight: 6, opacity: 0.75, interactive: false }),
        L.polyline(pts, { color: "#8a1c7c", weight: 3, dashArray: "8 8", opacity: 1, interactive: false })]).addTo(map);
      var mk = function (p, code) { return L.marker(p, { keyboard: false, interactive: false, icon: L.divIcon({ className: "", html: '<span class="lbl">' + code + "</span>", iconSize: null }) }).addTo(map); };
      depM = mk(pts[0], s.dep); arrM = mk(pts[pts.length - 1], s.arr);
    }
    var t = unwrap(track.concat([[s.lat, s.lon]]));
    if (!trackLine) trackLine = L.polyline(t, { color: "#0b63ce", weight: 5, opacity: 0.95, interactive: false }).addTo(map); else trackLine.setLatLngs(t);
    shown = t[t.length - 1];
    var icon = '<svg class="plane" width="46" height="46" viewBox="0 0 24 24" style="transform:rotate(' + Math.round(s.hdg || 0) + 'deg)"><path fill="#fff" stroke="#0b1522" stroke-width="1.2" stroke-linejoin="round" d="M12 1.5c.9 0 1.5 1 1.5 2.3V9l8 4.8v2l-8-2.5v4.9l2.3 1.7V21.5L12 20.5l-3.8 1V19.9l2.3-1.7v-4.9l-8 2.5v-2l8-4.8V3.8c0-1.3.6-2.3 1.5-2.3z"/></svg>';
    if (!plane) plane = L.marker(shown, { keyboard: false, interactive: false, zIndexOffset: 1000, icon: L.divIcon({ className: "", html: icon, iconSize: [46, 46], iconAnchor: [23, 23] }) }).addTo(map);
    else { plane.setLatLng(shown); var svg = plane.getElement() && plane.getElement().querySelector("svg"); if (svg) svg.style.transform = "rotate(" + Math.round(s.hdg || 0) + "deg)"; }
    if (follow) view(s, false);
  }
  // between updates the aircraft keeps moving along its heading, so sighted viewers see it glide rather than jump
  setInterval(function () {
    renderAge();
    var s = last;
    if (!s || !plane || !shown || s.ended || s.stopped || s.lat === undefined || !(s.gs > 3)) return;
    var dt = (Date.now() - lastAt) / 1000 + (age || 0);
    if (dt > 30) return;
    var d = s.gs * dt / 3600 / 60, r = Math.PI / 180;
    var p = [s.lat + d * Math.cos(s.hdg * r), shown[1] + d * Math.sin(s.hdg * r) / Math.max(0.05, Math.cos(s.lat * r))];
    plane.setLatLng(p);
    if (follow && map) map.panTo(p, { animate: true, duration: 0.9, easeLinearity: 1 });
  }, 1000);

  // ---- data ----
  function next(s) {
    var ms = !s ? 15000 : (s.ended || s.stopped) ? 60000 : (s.ground && s.gs > 2) || (!s.ground && s.toGo !== undefined && (s.toGo < 40 || (s.total > 0 && s.total - s.toGo < 25))) ? 5000 : 15000;
    clearTimeout(timer);
    timer = setTimeout(load, ms);
  }
  function load() {
    if (document.hidden) { timer = null; return; }
    fetch("/api/flight/" + id, { cache: "no-store" }).then(function (r) {
      if (r.status === 404) { set("status", "This link does not belong to a shared flight. Check it with the pilot who sent it."); return null; }
      return r.json();
    }).then(function (d) {
      if (!d) return;
      if (!d.state) { set("status", "The pilot is not sharing a flight right now. This page updates by itself when they do."); next(null); return; }
      last = d.state; age = d.age; lastAt = Date.now();
      render(last); renderAge();
      try { drawMap(last, d.track || []); } catch (e) { }
      next(last);
    }).catch(function () { next(last); });
  }
  document.addEventListener("visibilitychange", function () { if (!document.hidden) load(); });
  load();
})();
</script>
</body>
</html>`;
