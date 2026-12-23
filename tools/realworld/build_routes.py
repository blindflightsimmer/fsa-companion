"""Nightly real-world routes for FSA Companion's Where to fly next (FsaRealWorldRoutes reads the output).

Run daily by .github/workflows/realworld-routes.yml. For as many of BVI's airports as OpenSky's daily allowance reads
(every airport in the schedule, departure or arrival, so a route added to a new airport brings that airport in the
next day; never-read airports first, then the longest unread), it reads the previous day's departures from the OpenSky Network, keeps airline flights only (an ICAO
airline callsign: three letters then a digit), counts them per destination with their aircraft types, and writes
one JSON file. Callsigns are dropped: no airline is ever named. Airports not read tonight keep their last data.

A single day is a thin sample where OpenSky has few receivers (GCLP on 16 December 2026: 5 flights to 2 islands), so
each airport also has "more", routes its latest reading did not see:
  - seen by an earlier reading in the last KEEP_DAYS days, with that reading's figures and "day";
  - seen flown the other way, into this airport, with "back": 1 and that flight's own figures and "day".
They are apart from "routes" because FSA Companion before 1.47.2 reads only "routes" and would give them the wrong day.

Environment:
  OPENSKY_CLIENT_ID, OPENSKY_CLIENT_SECRET  an OpenSky API client (account page, API client). Missing: exit quietly.
  FSA_API_KEY                               BVI's FS Airlines key, for the schedule's departure airports (one call).
  PREVIOUS                                  last night's file (kept airports and where the rotation stopped).
  OUT                                       where to write tonight's file.
  AIRCRAFT_DB                               OpenSky's aircraft database CSV (icao24 to type), downloaded when missing.
  TAR1090_DB                                tar1090-db's aircraft.csv.gz (icao24;registration;type;...), downloaded when
                                            missing. Updated far more often than OpenSky's, so it wins where both know an
                                            aircraft: with OpenSky's alone 17 % of routes had no type (newer aircraft).
  FLIGHTS_FIXTURE                           tests only: a JSON file of {airport: [flights]} instead of OpenSky.
"""
import csv
import datetime
import gzip
import json
import math
import os
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

TOKEN_URL = "https://auth.opensky-network.org/auth/realms/opensky-network/protocol/openid-connect/token"
DEPARTURES = "https://opensky-network.org/api/flights/departure"
AIRCRAFT_DB_URLS = [
    "https://opensky-network.org/datasets/metadata/aircraftDatabase.csv",
    "https://s3.opensky-network.org/data-samples/metadata/aircraftDatabase.csv",
]
TAR1090_DB_URL = "https://github.com/wiedehopf/tar1090-db/raw/csv/aircraft.csv.gz"
FSA_ENDPOINT = "https://www.fsairlines.net/va_interface2.php"
VA_ID = 47011
PER_RUN = 160                   # tried a run; the daily allowance (4,000 credits, ~30 an airport) stops it at ~130
EXTRA_AIRPORTS = 300            # the busiest real-world destinations the airline does not serve yet, read with what is left
FRESH_DAYS = 7                  # a schedule airport read within this many days waits behind the extra airports
KEEP_DAYS = 28                  # a route an earlier reading saw is kept this long: about four readings of each airport
MAX_WAIT_S = 3 * 3600           # OpenSky asks to wait (credits come back 24 h after use): wait this long, at most, then stop
AIRLINE_CALLSIGN = re.compile(r"^[A-Z]{3}\d")
UA = {"User-Agent": "FSACompanion-realworld"}


def log(msg):
    print(msg, flush=True)


def http_json(url, headers=None, data=None, timeout=60):
    req = urllib.request.Request(url, data=data, headers={**UA, **(headers or {})})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return json.loads(r.read().decode("utf-8"))


def bvi_airports(key):
    """Every airport in BVI's schedule, departure or arrival."""
    q = urllib.parse.urlencode({"function": "getRouteList", "va_id": VA_ID, "apikey": key, "format": "json"})
    d = http_json(f"{FSA_ENDPOINT}?{q}")
    if d.get("status") != "SUCCESS":
        raise RuntimeError(f"FS Airlines answered {d.get('status')}")
    found = set()
    for r in d["data"]:
        for k in ("dep", "arr"):
            code = (r.get(k) or "").strip().upper()
            if len(code) == 4:
                found.add(code)
    return sorted(found)


def opensky_token(client_id, secret):
    data = urllib.parse.urlencode({"grant_type": "client_credentials", "client_id": client_id, "client_secret": secret}).encode()
    return http_json(TOKEN_URL, {"Content-Type": "application/x-www-form-urlencoded"}, data)["access_token"]


def aircraft_types(path):
    """icao24 (lower case) to ICAO type code, from OpenSky's aircraft database."""
    if not os.path.exists(path):
        for url in AIRCRAFT_DB_URLS:
            try:
                log(f"downloading the aircraft database from {url}")
                urllib.request.urlretrieve(url, path)
                break
            except (urllib.error.URLError, OSError) as ex:
                log(f"  failed: {ex}")
    types = {}
    if os.path.exists(path):
        with open(path, encoding="utf-8", errors="replace", newline="") as f:
            for row in csv.DictReader(f):
                icao, t = (row.get("icao24") or "").strip().lower(), (row.get("typecode") or "").strip().upper()
                if icao and re.fullmatch(r"[A-Z0-9]{2,4}", t):
                    types[icao] = t
    log(f"{len(types)} aircraft with a type")
    return types


def tar1090_types(path):
    """icao24 (lower case) to ICAO type code, from tar1090-db (semicolon separated: icao24;registration;type;...)."""
    if not os.path.exists(path):
        try:
            log(f"downloading the tar1090 aircraft database from {TAR1090_DB_URL}")
            urllib.request.urlretrieve(TAR1090_DB_URL, path)
        except (urllib.error.URLError, OSError) as ex:
            log(f"  failed: {ex}")
    types = {}
    if os.path.exists(path):
        try:
            with gzip.open(path, "rt", encoding="utf-8", errors="replace") as f:
                for line in f:
                    p = line.split(";")
                    if len(p) < 3:
                        continue
                    icao, t = p[0].strip().lower(), p[2].strip().upper()
                    if re.fullmatch(r"[0-9a-f]{6}", icao) and re.fullmatch(r"[A-Z0-9]{2,4}", t):
                        types[icao] = t
        except (OSError, EOFError) as ex:
            log(f"  could not read {path}: {ex}")
    log(f"{len(types)} aircraft with a type in tar1090-db")
    return types


def all_types():
    """Both databases: tar1090-db's type wins where both know an aircraft (it is the fresher one)."""
    types = aircraft_types(os.environ.get("AIRCRAFT_DB", "aircraftDatabase.csv"))
    fresh = tar1090_types(os.environ.get("TAR1090_DB", "tar1090-aircraft.csv.gz"))
    added = sum(1 for k in fresh if k not in types)
    types.update(fresh)
    log(f"{len(types)} aircraft with a type in all ({added} only in tar1090-db)")
    return types


def departures(airport, begin, end, token, fixture):
    """Yesterday's departures; None when OpenSky asks to stop for now (rate limit), with the wait in RETRY_AFTER."""
    if fixture is not None:
        return fixture.get(airport, [])
    url = f"{DEPARTURES}?airport={airport}&begin={begin}&end={end}"
    try:
        return http_json(url, {"Authorization": f"Bearer {token}"})
    except urllib.error.HTTPError as ex:
        if ex.code == 404:
            return []           # OpenSky's answer for no flights
        if ex.code == 429:
            try:
                RETRY_AFTER[0] = int(ex.headers.get("X-Rate-Limit-Retry-After-Seconds") or 0)
            except ValueError:
                RETRY_AFTER[0] = 0
            log(f"rate limited at {airport} (retry after {RETRY_AFTER[0]} s)")
            return None
        log(f"{airport}: HTTP {ex.code}")
        return []
    except (urllib.error.URLError, TimeoutError, json.JSONDecodeError) as ex:
        log(f"{airport}: {ex}")
        return []


RETRY_AFTER = [0]


def routes_from(airport, flights, types):
    """[{to, n, types}] for one airport: airline flights only, busiest first. No callsign kept."""
    counts = {}
    for f in flights:
        cs = (f.get("callsign") or "").strip().upper()
        to = (f.get("estArrivalAirport") or "").strip().upper()
        if not AIRLINE_CALLSIGN.match(cs) or len(to) != 4 or to == airport:
            continue
        r = counts.setdefault(to, {"to": to, "n": 0, "types": {}})
        r["n"] += 1
        t = types.get((f.get("icao24") or "").strip().lower())
        if t:
            r["types"][t] = r["types"].get(t, 0) + 1
    return sorted(counts.values(), key=lambda r: (-r["n"], r["to"]))


def earlier_routes(previous, latest, oldest):
    """The routes this airport's readings before the latest saw and the latest did not, each with the day it was seen.

    previous is the airport's record before tonight, latest its new routes, oldest the first day still kept."""
    seen = {r["to"] for r in latest}
    found = []
    # its latest reading first, then what that one had kept from before: the newest sighting of a route wins
    before = [dict(r, day=previous.get("day", "")) for r in previous.get("routes", [])]
    before += [r for r in previous.get("more", []) if not r.get("back")]
    for r in before:
        if r["to"] not in seen and r.get("day", "") >= oldest:
            seen.add(r["to"])
            found.append(r)
    return found


def add_way_back(airports):
    """Adds to each airport the routes only seen flown into it: an airline that flies there flies back too.

    Worked out afresh from real sightings every run, never from another way back."""
    into = {}
    for dep, v in airports.items():
        for r in v["routes"] + v.get("more", []):
            if r["to"] in airports:
                into.setdefault(r["to"], []).append({"to": dep, "n": r["n"], "types": r["types"], "day": r.get("day", v["day"]), "back": 1})
    for ap, v in airports.items():
        seen = {r["to"] for r in v["routes"] + v.get("more", [])}
        more = v.get("more", []) + [r for r in into.get(ap, []) if r["to"] not in seen]
        v.pop("more", None)
        if more:
            v["more"] = sorted(more, key=lambda r: (-r["n"], r["to"]))


def main():
    cid, secret = os.environ.get("OPENSKY_CLIENT_ID", ""), os.environ.get("OPENSKY_CLIENT_SECRET", "")
    fixture_path = os.environ.get("FLIGHTS_FIXTURE")
    if not fixture_path and not (cid and secret):
        log("No OpenSky API client set (OPENSKY_CLIENT_ID / OPENSKY_CLIENT_SECRET): nothing to do.")
        return 2
    out = os.environ.get("OUT", "realworld-routes.json")
    previous = {}
    if os.path.exists(os.environ.get("PREVIOUS", "")):
        try:
            previous = json.load(open(os.environ["PREVIOUS"], encoding="utf-8"))
        except (OSError, json.JSONDecodeError):
            previous = {}
    fixture = json.load(open(fixture_path, encoding="utf-8")) if fixture_path else None
    airports = sorted(fixture) if fixture is not None else bvi_airports(os.environ["FSA_API_KEY"])
    log(f"{len(airports)} airports in BVI's schedule")

    # the order of reading, so the file grows without the airline's own airports going stale:
    #   1. schedule airports never read or older than a week (a newly scheduled airport is read the next day)
    #   2. the busiest real-world destinations the airline does not serve yet, never read first, then oldest: where a
    #      new route leads, so a roster can carry on from there
    #   3. the rest of the schedule airports, oldest first
    old = previous.get("airports", {})
    sched = set(airports)
    flights_to = {}
    for v in old.values():
        for r in v.get("routes", []):
            to = r.get("to", "")
            if len(to) == 4 and to not in sched:
                flights_to[to] = flights_to.get(to, 0) + int(r.get("n", 0))
    extras = sorted(flights_to, key=lambda a: (-flights_to[a], a))[:EXTRA_AIRPORTS]
    stale_before = (datetime.datetime.now(datetime.timezone.utc).date() - datetime.timedelta(days=FRESH_DAYS)).isoformat()
    day_of = lambda a: old.get(a, {}).get("day", "")
    tier1 = sorted((a for a in airports if day_of(a) < stale_before), key=lambda a: (day_of(a), a))
    tier2 = sorted(extras, key=lambda a: (day_of(a), -flights_to[a], a))
    tier3 = sorted((a for a in airports if day_of(a) >= stale_before), key=lambda a: (day_of(a), a))
    order = tier1 + tier2 + tier3
    tonight = order[:min(PER_RUN, len(order))]
    log(f"{len(tier1)} schedule airports due, {len(extras)} extra airports, {len(tier3)} schedule airports fresh")

    day = datetime.datetime.now(datetime.timezone.utc).date() - datetime.timedelta(days=1)
    begin = int(datetime.datetime(day.year, day.month, day.day, tzinfo=datetime.timezone.utc).timestamp())
    end = begin + 86399
    token = opensky_token(cid, secret) if fixture is None else ""
    types = all_types() if fixture is None else {}

    kept = {k: v for k, v in previous.get("airports", {}).items() if k in sched or k in set(extras)}
    oldest = (day - datetime.timedelta(days=KEEP_DAYS)).isoformat()
    # way-back routes are worked out afresh below, and earlier sightings age out whether the airport is read tonight or not
    for v in kept.values():
        v["more"] = [r for r in v.get("more", []) if not r.get("back") and r.get("day", "") >= oldest]
    done = 0
    waited = 0
    stopped = False
    for ap in tonight:
        flights = departures(ap, begin, end, token, fixture)
        # the allowance comes back 24 h after it was used: a run that starts a little early (GitHub's schedule drifts)
        # waits for it rather than reading nothing, as on 2 December
        while flights is None and 0 < RETRY_AFTER[0] and waited + RETRY_AFTER[0] <= MAX_WAIT_S and done == 0:
            log(f"waiting {RETRY_AFTER[0] + 30} s for OpenSky's allowance")
            time.sleep(RETRY_AFTER[0] + 30)
            waited += RETRY_AFTER[0] + 30
            if fixture is None:
                token = opensky_token(cid, secret)   # tokens last 30 minutes
            flights = departures(ap, begin, end, token, fixture)
        if flights is None:
            log("stopping for today: the allowance is used")
            stopped = True
            break
        latest = routes_from(ap, flights, types)
        kept[ap] = {"day": day.isoformat(), "routes": latest, "more": earlier_routes(kept.get(ap, {}), latest, oldest)}
        done += 1
        if fixture is None:
            time.sleep(1)
    add_way_back(kept)
    result = {
        "generated": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "source": "OpenSky Network (opensky-network.org), departures seen by its receivers",
        "airports": dict(sorted(kept.items())),
    }
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    with open(out, "w", encoding="utf-8") as f:
        json.dump(result, f, separators=(",", ":"))
    log(f"read {done} of {len(tonight)} airports{' (allowance used)' if stopped else ''}; {len(kept)} airports in the file "
        f"({sum(1 for k in kept if k in sched)} of {len(airports)} schedule airports, {sum(1 for k in kept if k not in sched)} more)")
    more = [r for v in kept.values() for r in v.get("more", [])]
    log(f"{sum(len(v['routes']) for v in kept.values())} routes in the latest readings, {sum(1 for r in more if not r.get('back'))} kept "
        f"from earlier ones, {sum(1 for r in more if r.get('back'))} seen only the other way")
    if done == 0 and fixture is None:
        return 2   # nothing new: keep the published file as it is
    return 0


if __name__ == "__main__":
    sys.exit(main())
