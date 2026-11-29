"""Builds src/FsaCompanion/Resources/world.json.gz from Natural Earth (public domain, naturalearthdata.com).

The Live flights tab says where a flight is from this: the major city it is near, the country (and the state or
province in the US, Canada and Australia) it is over, or the sea or ocean. Run it again only to refresh the data:

    python -I tools/world-gen/build_world.py <folder with the Natural Earth geojson files>

Inputs (from github.com/nvkelso/natural-earth-vector, folder geojson):
    ne_10m_populated_places_simple.geojson
    ne_50m_admin_0_countries.geojson
    ne_50m_admin_1_states_provinces.geojson
    ne_50m_geography_marine_polys.geojson

Output, gzipped JSON, coordinates as integers in hundredths of a degree (about 1 km):
    {"cities":   [[name, country, population, lat, lon], ...],          population >= 50,000
     "countries":[[name, [[lat, lon, lat, lon, ...], ...]], ...],        outer rings only
     "states":   [[name, country, [ring, ...]], ...],                    US, Canada, Australia
     "seas":     [[name, [ring, ...]], ...]}
Holes are left out: where shapes nest (Lesotho in South Africa, a bay in an ocean) the reader takes the smallest
shape containing the point.
"""
import gzip
import json
import os
import sys

MIN_CITY_POP = 50_000
STATE_COUNTRIES = {"United States of America", "Canada", "Australia"}

# Natural Earth's long names, made the way a pilot says them
COUNTRY_NAMES = {
    "United States of America": "United States",
    "Russian Federation": "Russia",
    "Republic of Korea": "South Korea",
    "Korea": "South Korea",
    "Dem. Rep. Korea": "North Korea",
    "Democratic People's Republic of Korea": "North Korea",
    "Lao PDR": "Laos",
    "Lao People's Democratic Republic": "Laos",
    "Syrian Arab Republic": "Syria",
    "Islamic Republic of Iran": "Iran",
    "Republic of Moldova": "Moldova",
    "Viet Nam": "Vietnam",
    "Brunei Darussalam": "Brunei",
    "Republic of the Congo": "Congo",
    "Democratic Republic of the Congo": "Democratic Republic of the Congo",
    "Côte d'Ivoire": "Ivory Coast",
    "Czech Republic": "Czechia",
    "The Gambia": "Gambia",
    "Bosnia and Herz.": "Bosnia and Herzegovina",
    "Macedonia": "North Macedonia",
    "eSwatini": "Eswatini",
    "Kingdom of eSwatini": "Eswatini",
    "Timor-Leste": "East Timor",
    "Turks and Caicos Is.": "Turks and Caicos Islands",
    "Republic of Cabo Verde": "Cape Verde",
    "Curaçao": "Curacao",
    "São Tomé and Principe": "Sao Tome and Principe",
    # the city file's spellings, so a city's country matches the country it is in
    "Congo (Brazzaville)": "Congo",
    "Congo (Kinshasa)": "Democratic Republic of the Congo",
    "Guinea Bissau": "Guinea-Bissau",
    "Hong Kong S.A.R.": "Hong Kong",
    "Macau S.A.R": "Macao",
    "The Bahamas": "Bahamas",
}

# sea names in English, as a pilot would say them
SEA_NAMES = {
    "Bahía de Campeche": "Bay of Campeche",
    "Río de la Plata": "Rio de la Plata",
    "Golfo de Panamá": "Gulf of Panama",
    "Golfo de California": "Gulf of California",
    "Golfe du Lion": "Gulf of Lion",
    "Golfo San Jorge": "Gulf of San Jorge",
    "The North Western Passages": "Northwest Passages",
}


def country(name):
    return COUNTRY_NAMES.get(name, name)


def load(folder, name):
    with open(os.path.join(folder, name + ".geojson"), encoding="utf-8") as f:
        return json.load(f)["features"]


def outer_rings(geometry):
    if geometry is None:
        return []
    t, c = geometry["type"], geometry["coordinates"]
    polys = [c] if t == "Polygon" else c if t == "MultiPolygon" else []
    rings = []
    for poly in polys:
        ring, flat, last = poly[0], [], None
        for lon, lat, *_ in ring:
            q = (round(lat * 100), round(lon * 100))
            if q != last:
                flat.extend(q)
                last = q
        if len(flat) >= 8:   # at least four points
            rings.append(flat)
    return rings


def title(name):
    return name.title() if name.isupper() else name


def main(folder, out):
    cities = []
    for f in load(folder, "ne_10m_populated_places_simple"):
        p = f["properties"]
        pop = p.get("pop_max") or 0
        if pop < MIN_CITY_POP:
            continue
        # nameascii: the plain spelling ("Sao Paulo") reads well and avoids the file's broken accents
        cities.append([p["nameascii"], country(p["adm0name"]), int(pop), round(p["latitude"] * 100), round(p["longitude"] * 100)])

    countries = []
    for f in load(folder, "ne_50m_admin_0_countries"):
        p = f["properties"]
        rings = outer_rings(f["geometry"])
        if rings:
            countries.append([country(p.get("NAME_LONG") or p["NAME"]), rings])

    states = []
    for f in load(folder, "ne_50m_admin_1_states_provinces"):
        p = f["properties"]
        if p.get("admin") not in STATE_COUNTRIES:
            continue
        rings = outer_rings(f["geometry"])
        if rings and p.get("name"):
            states.append([p["name"], country(p["admin"]), rings])

    seas = []
    for f in load(folder, "ne_50m_geography_marine_polys"):
        p = f["properties"]
        if p.get("featurecla") in ("reef", "river") or not p.get("name"):
            continue
        rings = outer_rings(f["geometry"])
        if rings:
            name = title(p["name"])
            seas.append([SEA_NAMES.get(name, name), rings])

    data = {"cities": cities, "countries": countries, "states": states, "seas": seas}
    raw = json.dumps(data, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    with gzip.open(out, "wb", compresslevel=9) as g:
        g.write(raw)
    print(f"{len(cities)} cities, {len(countries)} countries, {len(states)} states, {len(seas)} seas; "
          f"{len(raw) // 1024} KB raw, {os.path.getsize(out) // 1024} KB gzipped -> {out}")


if __name__ == "__main__":
    here = os.path.dirname(os.path.abspath(__file__))
    target = os.path.join(here, "..", "..", "src", "FsaCompanion", "Resources", "world.json.gz")
    os.makedirs(os.path.dirname(target), exist_ok=True)
    main(sys.argv[1], os.path.normpath(target))
