"""Builds FSA Companion's tour catalogue (data/tours.json, read by FsaTours).

Run by hand when tours are added or changed:
    python tools/tours/build_tours.py [--db path\\to\\fs2024.sqlite] [--schedule getRouteList.json]

Sources: tours_src.txt (written by hand) and famous.txt (same folder, optional: "Name | description | class | ICAOs",
kept in the order given), plus tours worked out from the airline's schedule (one country in depth, a hub and its spokes).

Every airport must be in the navigation database, have an ILS and a runway long enough for the tour's aircraft class;
every leg must be within what the class flies. An airport that fails is left out of its tour (reported), a tour left
with fewer than three legs or with a leg too long is left out whole (reported). So a pilot never meets a tour stop
without an ILS, whether or not their own copy of the app has a navigation database.

The ILS must be an ordinary one: a glidepath of 2 to 4 degrees that leads to the runway. A steeper one (London City,
Chambery, Lugano) or one in DIFFICULT (Innsbruck's localizer ends in a visual turn; Eagle's is an LDA) does not count,
because most pilots of this app fly by ear. Only a tour of kind Skill may keep such an airport: it is then listed in
the tour's "hard" field, the app says so, and the app never features that tour.
"""
import argparse
import collections
import datetime
import glob
import json
import math
import os
import re
import sqlite3
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))

# class: (shortest longest-runway in feet, longest leg in nm, shortest leg in nm)
CLASSES = {
    "regional": (4500, 900, 30),
    "narrow": (6000, 3100, 60),
    "wide": (8000, 8300, 150),
    "a380": (9000, 8300, 150),
    "any": (6000, 3100, 60),
}
# glidepath, in degrees, of an ILS that counts as an ordinary one
GS_MIN, GS_MAX = 2.0, 4.0
# airports whose "ILS" in the navigation database does not lead to the runway, whatever its angle: checked by hand
DIFFICULT = {
    "LOWI": "the localizer approach ends in a visual turn to the runway",
    "KEGE": "the approach is an offset LDA into a valley",
}
KINDS = ["Geography", "World", "Aircraft", "Real world", "Historic", "Skill", "Seasonal", "Fun", "Airline"]

# ICAO prefix to region, for the tours worked out from the schedule
def region_of(icao):
    c = icao[0]
    if c in "EL" or icao[:2] in ("BI", "BG", "GC", "UK", "UM", "UL", "UU"):
        return "Europe"
    if c in "KCP" and icao[:2] not in ("PH", "PG", "PK", "PT"):
        return "North America"
    if c == "M":
        return "North America"
    if c == "T":
        return "Caribbean"
    if c == "S":
        return "South America"
    if c in "FGHD":
        return "Africa"
    if c == "O":
        return "Middle East"
    if c in "VRZUW":
        return "Asia"
    if c in "YNA" or icao[:2] in ("PH", "PG", "PK", "PT"):
        return "Oceania"
    return "World"


def nm(a, b):
    la1, lo1, la2, lo2 = map(math.radians, (a[0], a[1], b[0], b[1]))
    h = math.sin((la2 - la1) / 2) ** 2 + math.cos(la1) * math.cos(la2) * math.sin((lo2 - lo1) / 2) ** 2
    return 3440.065 * 2 * math.asin(min(1.0, math.sqrt(h)))


def load_airports(db):
    """Airports with a runway of 3,500 ft or more. "ils" counts the ordinary ILS transmitters (a glidepath of GS_MIN
    to GS_MAX degrees; a localizer alone or an LDA is not an ILS) and "steep" the others with a glidepath, standing at
    the airport: by
    position (within about 3 nm), not by the database's own airport link or its per-airport count, because both are
    empty for an airport that an add-on scenery replaced (KATL, VIDP, LIRF and KSFO all read "no ILS" by the count)."""
    con = sqlite3.connect(db)
    grid = collections.defaultdict(list)
    for lat, lon, gs in con.execute("SELECT laty, lonx, gs_pitch FROM ils WHERE laty IS NOT NULL AND lonx IS NOT NULL AND gs_pitch IS NOT NULL AND gs_pitch > 0"):
        grid[(round(lat * 10), round(lon * 10))].append((lat, lon, gs))
    out = {}
    for ident, icao, name, rwy, lat, lon in con.execute(
            "SELECT ident, icao, name, longest_runway_length, laty, lonx FROM airport "
            "WHERE longest_runway_length >= 3500"):
        code = (icao or ident or "").upper()
        if len(code) != 4:
            continue
        ky, kx = round(lat * 10), round(lon * 10)
        near = [p for dy in (-1, 0, 1) for dx in (-1, 0, 1) for p in grid.get((ky + dy, kx + dx), ())
                if nm((lat, lon), p[:2]) <= 3.0]
        ils = sum(1 for p in near if GS_MIN <= p[2] <= GS_MAX)
        if code not in out or (ils, len(near)) > (out[code]["ils"], out[code]["ils"] + out[code]["steep"]):
            out[code] = {"name": name or code, "rwy": rwy or 0, "ils": ils, "steep": len(near) - ils, "pos": (lat, lon)}
    return out


def slug(s):
    return re.sub(r"[^a-z0-9]+", "-", s.lower()).strip("-")


def nearest_path(codes, ap, loop):
    """The first airport, then always the nearest not yet visited: good enough for a tour, and stable."""
    rest = list(dict.fromkeys(codes))
    path = [rest.pop(0)]
    while rest:
        rest.sort(key=lambda c: (nm(ap[path[-1]]["pos"], ap[c]["pos"]), c))
        path.append(rest.pop(0))
    # a few passes of 2-opt, so the nearest-first path does not end with one long way back
    def length(p):
        q = p + [p[0]] if loop else p
        return sum(nm(ap[q[i]]["pos"], ap[q[i + 1]]["pos"]) for i in range(len(q) - 1))
    improved = True
    while improved:
        improved = False
        for i in range(1, len(path) - 1):
            for j in range(i + 1, len(path)):
                cand = path[:i] + path[i:j + 1][::-1] + path[j + 1:]
                if length(cand) + 1e-6 < length(path):
                    path, improved = cand, True
    return path


def build(defs, ap, report):
    tours, seen = [], set()
    for d in defs:
        rwy_min, leg_max, leg_min = CLASSES[d["class"]]
        codes, dropped, hard = [], [], []
        skill = d["kind"] == "Skill"
        for c in d["airports"]:
            a = ap.get(c)
            why = None
            if a is None:
                why = "not in the navigation database"
            elif a["ils"] + a["steep"] <= 0:
                why = "no ILS"
            elif c in DIFFICULT or a["ils"] <= 0:
                # an ILS in name only: kept in a Skill tour (and said), left out of every other
                if skill:
                    if c not in hard:
                        hard.append(c)
                else:
                    why = DIFFICULT.get(c, "its only ILS is steeper than %g degrees" % GS_MAX)
            elif a["rwy"] < rwy_min:
                why = f"longest runway {a['rwy']} ft, class needs {rwy_min}"
            # two stops closer together than the class flies are one stop: the first written is kept
            near = None if why else next((k for k in (codes[-1:] if d["ordered"] else codes)
                                          if k != c and nm(ap[k]["pos"], a["pos"]) < leg_min), None)
            if near:
                why = f"only {nm(ap[near]['pos'], a['pos']):.0f} nm from {near}"
            if why:
                dropped.append(f"{c} ({why})")
            else:
                codes.append(c)
        ordered = d["ordered"]
        loop = d["loop"]
        if loop and len(codes) > 1 and codes[0] == codes[-1]:
            codes = codes[:-1]
        if not ordered:
            if len(set(codes)) < 3:
                report.append(f"LEFT OUT {d['id']}: too few airports pass ({', '.join(dropped)})")
                continue
            codes = nearest_path(codes, ap, loop)
        # the same airport twice in a row (after a stop was left out) is one stop
        path = [c for i, c in enumerate(codes) if i == 0 or c != codes[i - 1]]
        if loop and path and path[-1] != path[0]:
            path.append(path[0])
        legs = [(path[i], path[i + 1], nm(ap[path[i]]["pos"], ap[path[i + 1]]["pos"])) for i in range(len(path) - 1)]
        if len(legs) < 3:
            report.append(f"LEFT OUT {d['id']}: fewer than three legs ({', '.join(dropped) or 'as written'})")
            continue
        bad = [f"{a}-{b} {n:.0f} nm" for a, b, n in legs if n > leg_max or n < leg_min]
        if bad:
            report.append(f"LEFT OUT {d['id']}: legs outside {leg_min}-{leg_max} nm for {d['class']}: {', '.join(bad)}")
            continue
        if d["id"] in seen:
            report.append(f"LEFT OUT {d['id']}: the id is used twice")
            continue
        seen.add(d["id"])
        if dropped:
            report.append(f"{d['id']}: left out {', '.join(dropped)}")
        t = {"id": d["id"], "name": d["name"], "kind": d["kind"], "region": d["region"], "class": d["class"],
             "blurb": d["blurb"], "airports": path, "nm": round(sum(n for _, _, n in legs)),
             "longest": round(max(n for _, _, n in legs))}
        if d.get("spot"):
            t["spotlightFrom"], t["spotlightTo"] = d["spot"]
        if d["types"]:
            t["types"] = d["types"]
        if d["cargo"]:
            t["cargo"] = True
        if d["months"]:
            t["months"] = d["months"]
        hard = [c for c in hard if c in path]
        if hard:
            t["hard"] = hard
        tours.append(t)
    return tours


def parse_src(path):
    defs = []
    for n, line in enumerate(open(path, encoding="utf-8"), 1):
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        p = [x.strip() for x in line.split("|")]
        if len(p) != 9:
            sys.exit(f"{path}:{n}: expected 9 fields, got {len(p)}")
        flags = p[6].split()
        spot = next((f[10:].split("..") for f in flags if f.startswith("spotlight=")), None)
        months = next(([int(m) for m in f[7:].split(",")] for f in flags if f.startswith("months=")), [])
        if p[4] not in CLASSES or p[2] not in KINDS:
            sys.exit(f"{path}:{n}: unknown class or kind")
        defs.append({"id": p[0], "name": p[1], "kind": p[2], "region": p[3], "class": p[4], "types": p[5].split(),
                     "loop": "loop" in flags, "ordered": "ordered" in flags, "cargo": "cargo" in flags, "months": months, "spot": spot,
                     "blurb": p[7], "airports": p[8].upper().split()})
    return defs


CLASS_WORDS = [("a380", "a380"), ("narrow", "narrow"), ("regional", "regional"), ("turboprop", "regional"), ("wide", "wide"), ("747", "wide"),
               ("777", "wide"), ("787", "wide"), ("a350", "wide"), ("a330", "wide"), ("a340", "wide"), ("md-11", "wide"),
               ("cargo", "wide"), ("long", "wide")]


FAMOUS_TYPES = [("a380", ["A38"]), ("747", ["B74"]), ("777", ["B77"])]


def parse_famous(path, taken):
    """Name | description | class words | ICAOs, in the order given (a researched list of well-known routes)."""
    defs = []
    if not os.path.exists(path):
        return defs
    for line in open(path, encoding="utf-8"):
        p = [x.strip() for x in line.strip().split("|")]
        if len(p) != 4 or line.startswith("#"):
            continue
        codes = [c for c in p[3].upper().split() if re.fullmatch(r"[A-Z]{4}", c)]
        if slug(p[0]) in taken or len(codes) < 4:
            continue
        low = p[2].lower()
        cls = next((c for w, c in CLASS_WORDS if w in low), "narrow")
        regions = collections.Counter(region_of(c) for c in codes)
        region = regions.most_common(1)[0][0] if regions.most_common(1)[0][1] >= len(codes) * 0.7 else "World"
        defs.append({"id": slug(p[0]), "name": p[0], "kind": "Historic" if re.search(r"19\d\d|histor|imperial|pan am|clipper|original", (p[0] + p[1]).lower()) else "Real world",
                     "region": region, "class": cls, "types": next((t for w, t in FAMOUS_TYPES if w in low), []),
                     "loop": codes[0] == codes[-1], "ordered": True,
                     "cargo": "cargo" in low or "freight" in low, "months": [], "blurb": p[1].rstrip(".") + ".", "airports": codes})
    return defs


def schedule_defs(schedule, ap):
    """From the airline's own schedule: one country in depth, and a hub with its busiest spokes."""
    rows = json.load(open(schedule, encoding="utf-8"))
    rows = rows.get("data", rows) if isinstance(rows, dict) else rows
    deps = collections.Counter()
    country = {}
    pairs = collections.Counter()
    for r in rows:
        d, a = (r.get("dep") or "").upper(), (r.get("arr") or "").upper()
        if len(d) != 4 or len(a) != 4:
            continue
        deps[d] += 1
        deps[a] += 1
        pairs[(d, a)] += 1
        country[d] = r.get("dep_country") or ""
        country[a] = r.get("arr_country") or ""
    ok = lambda c: c in ap and ap[c]["ils"] > 0 and c not in DIFFICULT and ap[c]["rwy"] >= 6000
    defs = []
    by_country = collections.defaultdict(list)
    for c, n in deps.most_common():
        if ok(c) and country.get(c):
            by_country[country[c]].append(c)
    for name, codes in sorted(by_country.items()):
        if len(codes) < 5:
            continue
        codes = codes[:9]
        defs.append({"id": "bvi-" + slug(name), "name": f"{name} in Depth", "kind": "Airline", "region": region_of(codes[0]),
                     "class": "narrow", "types": [], "loop": True, "ordered": False, "cargo": False, "months": [],
                     "blurb": f"The airline's own airports in {name}, in one loop.", "airports": codes})
    for hub, _ in deps.most_common(12):
        if not ok(hub):
            continue
        spokes = [a for (d, a), _ in pairs.most_common() if d == hub and (a, hub) in pairs and ok(a)
                  and 80 <= nm(ap[hub]["pos"], ap[a]["pos"]) <= 1500][:4]
        if len(spokes) < 3:
            continue
        path = []
        for s in spokes:
            path += [hub, s]
        path.append(hub)
        defs.append({"id": "bvi-spokes-" + hub.lower(), "name": f"{ap[hub]['name']} Spokes", "kind": "Airline",
                     "region": region_of(hub), "class": "narrow", "types": [], "loop": False, "ordered": True, "cargo": False,
                     "months": [], "blurb": f"Out and back from {ap[hub]['name']} on the airline's own scheduled flights.",
                     "airports": path})
    return defs


def main():
    ap_ = argparse.ArgumentParser()
    ap_.add_argument("--db", default=os.path.expandvars(r"%APPDATA%\MSFSBlindAssist\databases\fs2024.sqlite"))
    ap_.add_argument("--schedule", default=None)
    ap_.add_argument("--out", default=os.path.join(ROOT, "data", "tours.json"))
    args = ap_.parse_args()
    schedule = args.schedule or next(iter(glob.glob(os.path.expandvars(r"%APPDATA%\FSACompanion\apicache\getRouteList_*.json"))), None)
    airports = load_airports(args.db)
    defs = parse_src(os.path.join(HERE, "tours_src.txt"))
    defs += parse_famous(os.path.join(HERE, "famous.txt"), {d["id"] for d in defs})
    if schedule:
        defs += schedule_defs(schedule, airports)
    report = []
    tours = build(defs, airports, report)
    # the same stops in the same order under two names is one tour
    seen, unique = set(), []
    for t in tours:
        key = tuple(t["airports"])
        if key in seen:
            report.append(f"LEFT OUT {t['id']}: the same flights as another tour")
            continue
        seen.add(key)
        unique.append(t)
    os.makedirs(os.path.dirname(args.out), exist_ok=True)
    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"version": 1, "generated": datetime.date.today().isoformat(), "tours": unique}, f, indent=1)
        f.write("\n")
    print("\n".join(report))
    legs = [len(t["airports"]) - 1 for t in unique]
    print(f"\n{len(unique)} tours written to {args.out}; legs {min(legs)}-{max(legs)}; "
          f"{sum(1 for n in legs if n <= 6)} short, {sum(1 for n in legs if 6 < n <= 14)} medium, {sum(1 for n in legs if n > 14)} long")
    print(collections.Counter(t["kind"] for t in unique))


if __name__ == "__main__":
    main()
