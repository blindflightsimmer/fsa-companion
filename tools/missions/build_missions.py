"""Today's missions for FSA Companion: flights worth flying today because of something really happening.

Run daily by .github/workflows/missions.yml. Reads public feeds (BBC news RSS, USGS significant earthquakes), asks
Gemini to write up to five missions from them, adds relief missions for big earthquakes that Gemini did not cover,
checks every airport code against OurAirports, drops anything on a subject the app must not make a game of, and
writes missions.json. Nothing about any pilot is read or sent.

Environment: GEMINI_API_KEY (without it only the earthquake missions are written), OUT (file to write),
PREVIOUS (yesterday's file: kept when today's cannot be made). Exit code 2 = nothing new to publish.
"""
import csv, datetime, io, json, math, os, re, sys, time, urllib.error, urllib.request
import xml.etree.ElementTree as ET

MODELS = ["gemini-flash-latest", "gemini-3.5-flash", "gemini-3.8-flash", "gemini-flash-lite-latest"]
# never a mission, however the headline is worded (checked on the model's own words AND the headline it used)
BANNED = re.compile(r"\b(war|wars|killed|kills|killing|dead|death|deaths|dies|died|murder|shooting|shot|stabbing|terror\w*|"
                    r"attack\w*|bomb\w*|missile\w*|hostage\w*|massacre|genocide|crash\w*|rape\w*|abuse\w*|suicide|"
                    r"election\w*|referendum|coup|invasion|strike on|airstrike\w*)\b", re.I)


def get(url, timeout=30, data=None, headers=None):
    req = urllib.request.Request(url, data=data, headers={"User-Agent": "FSACompanion-missions", **(headers or {})})
    return urllib.request.urlopen(req, timeout=timeout).read()


def rss(url, n):
    out = []
    try:
        for item in ET.fromstring(get(url)).iter("item"):
            title = (item.findtext("title") or "").strip()
            desc = (item.findtext("description") or "").strip()
            if title:
                out.append(title + (": " + desc[:200] if desc else ""))
            if len(out) >= n:
                break
    except Exception as e:  # a feed that is down is simply left out
        print(f"feed failed {url}: {e}", file=sys.stderr)
    return out


def airports():
    """ICAO -> (name, lat, lon, type) for medium and large airports with scheduled service."""
    out = {}
    try:
        text = get("https://davidmegginson.github.io/ourairports-data/airports.csv", timeout=90).decode("utf-8")
        for r in csv.DictReader(io.StringIO(text)):
            code = (r.get("icao_code") or r.get("gps_code") or r.get("ident") or "").strip().upper()
            if len(code) == 4 and r["type"] in ("large_airport", "medium_airport"):
                out[code] = (r["name"], float(r["latitude_deg"]), float(r["longitude_deg"]), r["type"])
    except Exception as e:
        print(f"airports failed: {e}", file=sys.stderr)
    return out


def km(a, b, c, d):
    p = math.pi / 180
    h = math.sin((c - a) * p / 2) ** 2 + math.cos(a * p) * math.cos(c * p) * math.sin((d - b) * p / 2) ** 2
    return 12742 * math.asin(math.sqrt(h))


def earthquakes():
    out = []
    try:
        q = json.loads(get("https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/significant_week.geojson"))
        for f in q["features"]:
            p, g = f["properties"], f["geometry"]["coordinates"]
            if p.get("mag") is not None:
                out.append({"mag": float(p["mag"]), "place": p.get("place") or "", "lat": g[1], "lon": g[0], "time": p.get("time", 0)})
    except Exception as e:
        print(f"earthquakes failed: {e}", file=sys.stderr)
    return out


def prompt(today, world, sport, science, business, quakes):
    lines = lambda xs: "\n".join("- " + x for x in xs) or "- (none)"
    return f"""You write today's missions for the pilots of a virtual airline in a flight simulator. Today is {today}.

A mission is one flight worth flying today because of something really happening in the world. The pilot books a
passenger or cargo flight to a real airport and flies it in the simulator.

Below are today's real headlines and events. Write as many missions as the day's events really support: usually 5 to 10,
up to 12 on a busy day, fewer when little is going on. Never pad the list with weak ones. Rules:
- Each mission is tied to ONE item below. Do not invent events, names, dates or places.
- Good subjects: major sport (fly fans or teams in); culture, film, music and festivals; summits, state visits and big
  conferences (fly delegates and press in); science, space and technology events; business and trade (launches, fairs,
  cargo); weather; earthquakes and natural disasters as RELIEF or aid cargo flights; transport news; holidays.
- VARY them: no more than three missions of the same kind, and spread them across the world when the news allows.
- A summit or conference is fine, but stay neutral: never take a side, and never use elections, campaigns or party politics.
- Never make a mission out of war, terrorism, violent crime, a death or an air accident. Skip those items.
- Relief missions must be respectful: aid and supplies in, no jokes.
- "to_icao" is a real, major airport near the event, as its 4-letter ICAO code.
- "from_icao" is the 4-letter ICAO code of a major airport ONLY when the item itself says where people or goods come
  from (a visiting team's home city, for example). Otherwise it is null and the pilot starts wherever suits them.
- Tone: short, warm, a little fun where the subject allows. No emoji.

Answer with JSON only: a list of objects with these fields:
"title" (max 8 words), "why" (one sentence saying what is happening, max 25 words),
"task" (one sentence saying what to fly, max 25 words), "from_icao", "to_icao",
"kind" ("passengers" or "cargo"), "source" (the headline you used, shortened).

WORLD NEWS:
{lines(world)}

SPORT:
{lines(sport)}

SCIENCE AND ENVIRONMENT:
{lines(science)}

BUSINESS AND TECHNOLOGY:
{lines(business)}

SIGNIFICANT EARTHQUAKES THIS WEEK:
{lines([f"M{q['mag']} {q['place']}" for q in quakes])}
"""


def gemini(text, key):
    body = json.dumps({"contents": [{"parts": [{"text": text}]}],
                       "generationConfig": {"responseMimeType": "application/json", "temperature": 0.7}}).encode()
    for attempt in range(2):
        for model in MODELS:
            try:
                raw = get(f"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent", timeout=240,
                          data=body, headers={"Content-Type": "application/json", "x-goog-api-key": key})
                answer = json.loads(json.loads(raw)["candidates"][0]["content"]["parts"][0]["text"])
                if isinstance(answer, list):
                    print(f"gemini: {model} gave {len(answer)}", file=sys.stderr)
                    return answer
            except urllib.error.HTTPError as e:
                print(f"gemini: {model} HTTP {e.code}", file=sys.stderr)
            except Exception as e:
                print(f"gemini: {model} {type(e).__name__}", file=sys.stderr)
        time.sleep(60)
    return None


def clean(s, n):
    return re.sub(r"\s+", " ", str(s or "")).strip()[:n]


def main():
    out_path = os.environ.get("OUT", "missions.json")
    now = datetime.datetime.now(datetime.timezone.utc)
    ap = airports()
    if not ap:
        return 2   # no way to check an airport code: nothing is published
    quakes = earthquakes()
    missions = []
    key = os.environ.get("GEMINI_API_KEY", "").strip()
    if key:
        world = rss("https://feeds.bbci.co.uk/news/world/rss.xml", 30)
        sport = rss("https://feeds.bbci.co.uk/sport/rss.xml", 12)
        science = rss("https://feeds.bbci.co.uk/news/science_and_environment/rss.xml", 10)
        business = rss("https://feeds.bbci.co.uk/news/business/rss.xml", 8) + rss("https://feeds.bbci.co.uk/news/technology/rss.xml", 6)
        if world or sport or science or business or quakes:
            for m in gemini(prompt(now.strftime("%A %d %B %Y"), world, sport, science, business, quakes), key) or []:
                if not isinstance(m, dict):
                    continue
                to = clean(m.get("to_icao"), 4).upper()
                frm = clean(m.get("from_icao"), 4).upper()
                title, why, task, source = clean(m.get("title"), 80), clean(m.get("why"), 220), clean(m.get("task"), 220), clean(m.get("source"), 160)
                if to not in ap or not title or not why or not task:
                    print(f"dropped (airport or text): {title} {to}", file=sys.stderr)
                    continue
                if BANNED.search(" ".join([title, why, task, source])):
                    print(f"dropped (subject): {title}", file=sys.stderr)
                    continue
                if frm not in ap or frm == to:
                    frm = ""
                missions.append({"title": title, "why": why, "task": task, "kind": "cargo" if m.get("kind") == "cargo" else "passengers",
                                 "from": frm, "from_name": ap[frm][0] if frm else "", "to": to, "to_name": ap[to][0], "source": source})
                if len(missions) >= 12:
                    break
    # a big earthquake Gemini left out (or no key): a relief flight to the nearest large airport within 500 km
    large = [(c, v) for c, v in ap.items() if v[3] == "large_airport"]
    for q in sorted(quakes, key=lambda x: -x["mag"]):
        if q["mag"] < 6.5 or len(missions) >= 14 or now.timestamp() * 1000 - q["time"] > 4 * 86400000:
            continue
        near = min(large, key=lambda cv: km(q["lat"], q["lon"], cv[1][1], cv[1][2]), default=None)
        if near is None or km(q["lat"], q["lon"], near[1][1], near[1][2]) > 500 or any(m["to"] == near[0] for m in missions):
            continue
        missions.append({"title": "Earthquake relief flight", "why": f"A magnitude {q['mag']:.1f} earthquake struck {q['place']}.",
                         "task": f"Fly relief supplies and aid workers' equipment into {near[1][0]}.", "kind": "cargo",
                         "from": "", "from_name": "", "to": near[0], "to_name": near[1][0], "source": f"USGS: M{q['mag']:.1f} {q['place']}"})
    if not missions:
        print("no missions today", file=sys.stderr)
        return 2   # yesterday's file stays; the app shows nothing once it is a day old
    day = now.strftime("%Y-%m-%d")
    for i, m in enumerate(missions):
        m["id"] = f"{day}-{i + 1}"
    os.makedirs(os.path.dirname(out_path) or ".", exist_ok=True)
    with open(out_path, "w", encoding="utf-8") as f:
        json.dump({"generated": now.strftime("%Y-%m-%dT%H:%M:%SZ"), "date": day, "missions": missions}, f, ensure_ascii=False, indent=1)
    print(f"wrote {len(missions)} missions", file=sys.stderr)
    return 0


if __name__ == "__main__":
    sys.exit(main())
