"""The nightly job's memory: python tools/realworld/test_build_routes.py"""
import datetime
import json
import os
import tempfile
import unittest

import build_routes as b


def ago(n):
    return (datetime.datetime.now(datetime.timezone.utc).date() - datetime.timedelta(days=n)).isoformat()


def flight(to, n=1):
    return [{"callsign": "ABC12", "estArrivalAirport": to, "icao24": ""}] * n


def route(to, n, **more):
    return {"to": to, "n": n, "types": {}, **more}


class Memory(unittest.TestCase):
    def run_job(self, previous, flights):
        with tempfile.TemporaryDirectory() as d:
            paths = {k: os.path.join(d, k) for k in ("PREVIOUS", "FLIGHTS_FIXTURE", "OUT")}
            json.dump({"airports": previous}, open(paths["PREVIOUS"], "w"))
            json.dump(flights, open(paths["FLIGHTS_FIXTURE"], "w"))
            os.environ.update(paths)
            self.assertEqual(0, b.main())
            return json.load(open(paths["OUT"]))["airports"]

    def test_a_thin_day_keeps_what_earlier_readings_saw(self):
        out = self.run_job({"GCLP": {"day": ago(8), "routes": [route("LEMD", 5), route("GCLA", 2)],
                                     "more": [route("EGKK", 4, day=ago(15)), route("EDDF", 4, day=ago(60)), route("LEMD", 9, day=ago(15))]}},
                           {"GCLP": flight("GCLA", 3)})["GCLP"]
        self.assertEqual([("GCLA", 3)], [(r["to"], r["n"]) for r in out["routes"]])
        self.assertEqual([("LEMD", 5, ago(8)), ("EGKK", 4, ago(15))], [(r["to"], r["n"], r["day"]) for r in out["more"]])

    def test_a_route_seen_one_way_is_offered_back_with_that_flights_figures(self):
        out = self.run_job({}, {"GCLP": [], "EDDP": flight("GCLP", 2), "LEMD": flight("EDDP")})
        self.assertEqual([route("EDDP", 2, day=ago(1), back=1)], out["GCLP"]["more"])
        self.assertEqual([route("LEMD", 1, day=ago(1), back=1)], out["EDDP"]["more"])
        self.assertNotIn("more", out["LEMD"])

    def test_ways_back_are_never_built_on_ways_back(self):
        previous = {"AAAA": {"day": ago(2), "routes": [], "more": [route("BBBB", 1, day=ago(2), back=1)]},
                    "BBBB": {"day": ago(2), "routes": []}}
        out = self.run_job(previous, {"AAAA": [], "BBBB": []})
        self.assertNotIn("more", out["AAAA"])
        self.assertNotIn("more", out["BBBB"])


if __name__ == "__main__":
    unittest.main()
