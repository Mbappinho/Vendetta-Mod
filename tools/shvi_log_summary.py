#!/usr/bin/env python3
"""Summarise what Vendetta and its probe wrote to shvi.log or vise.log.

Usage: python3 tools/shvi_log_summary.py <log> [--since HH:MM] [--all]

Keeps the lines that matter after a play session: versions and start, the in-game test (test.on) and its
verdict, the probe's automatic appearance run, rivals born, encounters, fights that do not end, errors,
and automatic anomalies (missing natives or immediate post-Bring flee).
--all also lists every fight line. Exit code: 1 when the in-game test, probe, or anomaly check failed.
"""
import argparse
import re
import sys

STAMP = re.compile(r"^\[(\d\d):(\d\d):(\d\d)(?:\.\d+)?\]\s*(.*)$")

SECTIONS = [
    ("Start", [r"vendetta: loaded:", r"vendetta: loaded \(", r"loaded plugin 'vendetta", r"vendetta: gameui:",
               r"vendetta: crash-ring:", r"online session detected",
               r"vise_core bootstrap started;", r"Vendetta \S+ \(native \.NET\)", r"vendetta: natives", r"\bready: slot",
               r"core not found", r"core incompatible", r"unexpected build", r"vendetta_probe: loaded:",
               r"vendetta_probe: natives present"]),
    ("In-game test", [r"in-game test"]),
    ("Probe, appearance", [r"vendetta_probe: auto:", r"vendetta_probe: F5:", r"vendetta_probe: F6:",
                           r"vendetta_probe: clone"]),
    # The in-game test's own story is marked "vendetta: [test] ": these patterns leave it out.
    ("Rivals and encounters", [r"vendetta: rival created:", r"vendetta: encounter (started|ended):",
                               r"vendetta: no rival:", r"vendetta: spawn refused", r"vendetta: status:"]),
    ("Fights", [r"vendetta: fight going on for", r"vendetta: fight over after"]),
    ("Errors", [r"\berror\b", r"exception", r"faulted", r"crash", r"stopped on error", r"cannot start", r"\bfail\b",
                r"refused", r"VISE_ERR_", r"vendetta: natives missing", r"failed=[1-9]"]),
]

BROUGHT_BACK = re.compile(r"ped (\d+) brought back")
FLEES_HEALTH = re.compile(r"ped (\d+) flees \(health")
NATIVES_MISSING = re.compile(r"vendetta: natives missing")
POST_BRING_FLEE_WINDOW = 15


def parse(path):
    with open(path, encoding="utf-8", errors="replace") as f:
        for raw in f:
            line = raw.rstrip("\r\n")
            m = STAMP.match(line)
            if m:
                yield int(m.group(1)) * 60 + int(m.group(2)), line
            else:
                yield None, line


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("log")
    parser.add_argument("--since", help="only lines from this time (HH:MM, the log's clock)")
    parser.add_argument("--all", action="store_true", help="every fight line, not only the last ones")
    args = parser.parse_args()

    since = None
    if args.since:
        hh, mm = args.since.split(":")
        since = int(hh) * 60 + int(mm)

    found = {name: [] for name, _ in SECTIONS}
    compiled = [
        (name, [re.compile(p, re.IGNORECASE if name == "Errors" else 0) for p in patterns])
        for name, patterns in SECTIONS
    ]
    anomalies = []
    brought_at = {}
    line_index = 0
    passed_since = since is None
    for minute, line in parse(args.log):
        if since is not None:
            if minute is not None and minute >= since:
                passed_since = True
            if not passed_since:
                continue
        line_index += 1
        if NATIVES_MISSING.search(line):
            anomalies.append("missing natives: " + line)
        mb = BROUGHT_BACK.search(line)
        if mb:
            brought_at[mb.group(1)] = (line_index, line)
        mf = FLEES_HEALTH.search(line)
        if mf and mf.group(1) in brought_at:
            brought_idx, brought_line = brought_at[mf.group(1)]
            if line_index - brought_idx <= POST_BRING_FLEE_WINDOW:
                anomalies.append(
                    "ped " + mf.group(1) + " fled within " + str(line_index - brought_idx)
                    + " lines of being brought back: " + line
                )
                del brought_at[mf.group(1)]
        matched = False
        for name, patterns in compiled:
            if name == "Errors":
                if any(p.search(line) for p in patterns):
                    found[name].append(line)
            elif not matched and any(p.search(line) for p in patterns):
                found[name].append(line)
                matched = True

    failed = bool(anomalies)
    for name, _ in SECTIONS:
        lines = found[name]
        if name == "Fights" and not args.all:
            lines = lines[-12:]
        print("== " + name + " (" + str(len(found[name])) + ")")
        for line in lines:
            print("  " + line)
        print()

    if anomalies:
        print("== Anomalies (" + str(len(anomalies)) + ")")
        for anomaly in anomalies:
            print("  " + anomaly)
        print()

    test_over = [l for l in found["In-game test"] if "in-game test over:" in l]
    if test_over:
        m = re.search(r"(\d+)/(\d+) steps ok", test_over[-1])
        if m and m.group(1) != m.group(2):
            failed = True
        print("In-game test: " + (m.group(0) if m else test_over[-1]))
    verdicts = [l for l in found["Probe, appearance"] if "auto: verdict:" in l]
    if verdicts:
        v = verdicts[-1].split("auto: verdict:", 1)[1].strip()
        failed |= not (
            v.startswith("outfit copied completely")
            or v.startswith("complete after")
            or "faces to compare" in v
        )
        print("Probe verdict: " + v)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
