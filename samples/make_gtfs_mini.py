#!/usr/bin/env python3
"""Writes samples/gtfs-mini: a tiny GTFS Schedule in Transport Victoria's layout
(one folder per mode: 2 = metro train, 3 = tram, 4 = bus).

Stations and coordinates are real; the timetable is synthetic (a train every
15 minutes, 05:00 to 24:30). Standard library only. Run from the repo root:

    python3 samples/make_gtfs_mini.py
"""
import csv
import os

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "gtfs-mini")

STATIONS = {
    "FSS": ("Flinders Street", -37.8183, 144.9671),
    "RMD": ("Richmond", -37.8240, 144.9900),
    "SYR": ("South Yarra", -37.8384, 144.9925),
    "PRA": ("Prahran", -37.8497, 144.9898),
    "WIN": ("Windsor", -37.8562, 144.9919),
    "BCV": ("Balaclava", -37.8695, 144.9935),
    "RIP": ("Ripponlea", -37.8762, 144.9952),
    "ELS": ("Elsternwick", -37.8843, 145.0003),
    "GVE": ("Gardenvale", -37.8968, 145.0044),
    "NBN": ("North Brighton", -37.9049, 145.0026),
    "MBN": ("Middle Brighton", -37.9149, 144.9959),
    "BBH": ("Brighton Beach", -37.9263, 144.9893),
    "HAM": ("Hampton", -37.9381, 145.0014),
    "SHM": ("Sandringham", -37.9503, 145.0046),
    "HKN": ("Hawksburn", -37.8445, 145.0010),
    "TOR": ("Toorak", -37.8508, 145.0137),
    "ARM": ("Armadale", -37.8557, 145.0193),
    "MAL": ("Malvern", -37.8663, 145.0293),
    "CFD": ("Caulfield", -37.8770, 145.0425),
}

LINES = {
    "2-SHM": ("Sandringham", ["FSS", "RMD", "SYR", "PRA", "WIN", "BCV", "RIP", "ELS",
                              "GVE", "NBN", "MBN", "BBH", "HAM", "SHM"]),
    "2-FKN": ("Frankston", ["FSS", "RMD", "SYR", "HKN", "TOR", "ARM", "MAL", "CFD"]),
}

TRAM_STOPS = {
    "T-GLM": ("Glenferrie Rd/Malvern Rd #44", -37.8665, 145.0310, ["72"]),
    "T-CHH": ("Chapel St/High St #34", -37.8510, 144.9935, ["6"]),
    "T-FAR": ("Burwood Hwy/Middleborough Rd #71", -37.8580, 145.1530, ["75"]),
}
BUS_STOPS = {
    "B-BBH": ("Brighton Beach Railway Station/Beach Rd", -37.9268, 144.9880, ["600"]),
    "B-MAL": ("Malvern Station/Glenferrie Rd", -37.8668, 145.0280, ["624"]),
}


def write(folder, name, header, rows):
    path = os.path.join(OUT, folder, name)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(header)
        w.writerows(rows)


def hms(minutes):
    return f"{minutes // 60:02d}:{minutes % 60:02d}:00"


def metro():
    stops = []
    for code, (name, lat, lon) in STATIONS.items():
        sid = f"vic:rail:{code}"
        stops.append([sid, f"{name} Railway Station", lat, lon, 1, ""])
        for p in (1, 2):
            stops.append([f"{sid}:P{p}", f"{name} Railway Station Platform {p}", lat, lon, 0, sid])
    write("2", "stops.txt", ["stop_id", "stop_name", "stop_lat", "stop_lon", "location_type", "parent_station"], stops)

    write("2", "routes.txt", ["route_id", "agency_id", "route_short_name", "route_long_name", "route_type"],
          [[rid, "MTM", name, name, 2] for rid, (name, _) in LINES.items()])
    write("2", "calendar.txt", ["service_id", "monday", "tuesday", "wednesday", "thursday", "friday",
                                "saturday", "sunday", "start_date", "end_date"],
          [["ALL", 1, 1, 1, 1, 1, 1, 1, "20260101", "20271231"]])
    write("2", "calendar_dates.txt", ["service_id", "date", "exception_type"], [])

    trips, stop_times = [], []
    for rid, (name, codes) in LINES.items():
        for direction in (0, 1):
            order = codes if direction == 0 else list(reversed(codes))
            headsign = STATIONS[order[-1]][0]
            platform = 1 if direction == 0 else 2
            for start in range(5 * 60, 24 * 60 + 31, 15):
                tid = f"{rid}-{direction}-{hms(start).replace(':', '')}"
                trips.append([rid, "ALL", tid, headsign, direction])
                for seq, code in enumerate(order):
                    t = hms(start + seq * 3)
                    stop_times.append([tid, t, t, f"vic:rail:{code}:P{platform}", seq + 1])
    write("2", "trips.txt", ["route_id", "service_id", "trip_id", "trip_headsign", "direction_id"], trips)
    write("2", "stop_times.txt", ["trip_id", "arrival_time", "departure_time", "stop_id", "stop_sequence"], stop_times)


def surface(folder, stops, route_type):
    write(folder, "stops.txt", ["stop_id", "stop_name", "stop_lat", "stop_lon"],
          [[sid, name, lat, lon] for sid, (name, lat, lon, _) in stops.items()])
    routes = sorted({r for (_, _, _, rs) in stops.values() for r in rs})
    write(folder, "routes.txt", ["route_id", "agency_id", "route_short_name", "route_long_name", "route_type"],
          [[f"{folder}-{r}", "PTV", r, f"Route {r}", route_type] for r in routes])
    trips, stop_times = [], []
    for r in routes:
        tid = f"{folder}-{r}-1"
        trips.append([f"{folder}-{r}", "ALL", tid, "", 0])
        seq = 1
        for sid, (_, _, _, rs) in stops.items():
            if r in rs:
                stop_times.append([tid, "08:00:00", "08:00:00", sid, seq])
                seq += 1
    write(folder, "trips.txt", ["route_id", "service_id", "trip_id", "trip_headsign", "direction_id"], trips)
    write(folder, "stop_times.txt", ["trip_id", "arrival_time", "departure_time", "stop_id", "stop_sequence"], stop_times)


if __name__ == "__main__":
    metro()
    surface("3", TRAM_STOPS, 0)
    surface("4", BUS_STOPS, 3)
    print(f"Wrote {OUT}")
