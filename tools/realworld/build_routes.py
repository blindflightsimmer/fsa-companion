"""Nightly real-world routes for FSA Companion's Where to fly next (FsaRealWorldRoutes reads the output).

Run daily by .github/workflows/realworld-routes.yml. For a share of the airports BVI virtual flies from (all of them
over 5 days), it reads the previous day's departures from the OpenSky Network, keeps airline flights only (an ICAO
airline callsign: three letters then a digit), counts them per destination with their aircraft types, and writes
one JSON file. Callsigns are dropped: no airline is ever named. Airports not read tonight keep their last data.

Environment:
  OPENSKY_CLIENT_ID, OPENSKY_CLIENT_SECRET  an OpenSky API client (account page, API client). Missing: exit quietly.
  FSA_API_KEY                               BVI's FS Airlines key, for the schedule's departure airports (one call).
  PREVIOUS                                  last night's file (kept airports and where the rotation stopped).
  OUT                                       where to write tonight's file.
  AIRCRAFT_DB                               OpenSky's aircraft database CSV (icao24 to type), downloaded when missing.
  FLIGHTS_FIXTURE                           tests only: a JSON file of {airport: [flights]} instead of OpenSky.
"""
import csv
import datetime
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
FSA_ENDPOINT = "https://www.fsairlines.net/va_interface2.php"
VA_ID = 47011
PER_RUN = 160                   # tried a run; the daily allowance (4,000 credits, ~30 an airport) stops it at ~130
MAX_WAIT_S = 3 * 3600           # OpenSky asks to wait (credits come back 24 h after use): wait this long, at most, then stop
AIRLINE_CALLSIGN = re.compile(r"^[A-Z]{3}\d")
UA = {"User-Agent": "FSACompanion-realworld"}


def log(msg):
    print(msg, flush=True)


def http_json(url, headers=None, data=None, timeout=60):
    req = urllib.request.Request(url, data=data, headers={**UA, **(headers or {})})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return json.loads(r.read().decode("utf-8"))


def bvi_departure_airports(key):
    q = urllib.parse.urlencode({"function": "getRouteList", "va_id": VA_ID, "apikey": key, "format": "json"})
    d = http_json(f"{FSA_ENDPOINT}?{q}")
    if d.get("status") != "SUCCESS":
        raise RuntimeError(f"FS Airlines answered {d.get('status')}")
    return sorted({r["dep"].strip().upper() for r in d["data"] if len(r.get("dep", "").strip()) == 4})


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
    airports = sorted(fixture) if fixture is not None else bvi_departure_airports(os.environ["FSA_API_KEY"])
    log(f"{len(airports)} departure airports in BVI's schedule")

    per_night = min(PER_RUN, len(airports))
    start = int(previous.get("cursor", 0)) % len(airports) if airports else 0
    tonight = [airports[(start + i) % len(airports)] for i in range(min(per_night, len(airports)))]

    day = datetime.datetime.now(datetime.timezone.utc).date() - datetime.timedelta(days=1)
    begin = int(datetime.datetime(day.year, day.month, day.day, tzinfo=datetime.timezone.utc).timestamp())
    end = begin + 86399
    token = opensky_token(cid, secret) if fixture is None else ""
    types = aircraft_types(os.environ.get("AIRCRAFT_DB", "aircraftDatabase.csv")) if fixture is None else {}

    kept = {k: v for k, v in previous.get("airports", {}).items() if k in set(airports)}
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
        kept[ap] = {"day": day.isoformat(), "routes": routes_from(ap, flights, types)}
        done += 1
        if fixture is None:
            time.sleep(1)
    result = {
        "generated": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "source": "OpenSky Network (opensky-network.org), departures seen by its receivers",
        "cursor": (start + done) % len(airports) if airports else 0,
        "airports": dict(sorted(kept.items())),
    }
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    with open(out, "w", encoding="utf-8") as f:
        json.dump(result, f, separators=(",", ":"))
    log(f"read {done} of {len(tonight)} airports{' (allowance used)' if stopped else ''}; {len(kept)} of {len(airports)} airports in the file")
    if done == 0 and fixture is None:
        return 2   # nothing new: keep the published file as it is
    return 0


if __name__ == "__main__":
    sys.exit(main())
