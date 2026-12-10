#!/usr/bin/env python3
"""Record Open-iSCSI counters for the unprivileged node agent."""

import datetime
import json
import os
import pathlib
import re
import subprocess
import tempfile

COUNTERS = {
    "txdata_octets": "txDataOctets",
    "rxdata_octets": "rxDataOctets",
    "scsicmd_pdus": "scsiCommands",
    "scsirsp_pdus": "scsiResponses",
    "digest_err": "digestErrors",
    "timeout_err": "timeoutErrors",
    "eh_abort_cnt": "aborts",
}
HEADER = re.compile(r"^Stats for session \[sid: ([0-9]+),")
FIELD = re.compile(r"^\s+([a-z_]+):\s+([0-9]+)\s*$")


def read_sessions():
    result = subprocess.run(
        ["/usr/bin/iscsiadm", "-m", "session", "--stats"],
        capture_output=True, text=True, timeout=8, env={"LC_ALL": "C"},
    )
    if result.returncode == 21:  # Open-iSCSI reports that no matching sessions exist.
        return {}
    if result.returncode:
        raise RuntimeError(f"iscsiadm exited with {result.returncode}")
    sessions = {}
    current = None
    for line in result.stdout.splitlines():
        if header := HEADER.match(line):
            current = sessions.setdefault(header[1], {})
        elif current is not None and (field := FIELD.fullmatch(line)) and field[1] in COUNTERS:
            current[COUNTERS[field[1]]] = int(field[2])
    if not sessions and result.stdout.strip():
        raise RuntimeError("Unrecognized iscsiadm session headings")
    return sessions


def main():
    directory = pathlib.Path("/run/fastlinq-iscsi")
    started = datetime.datetime.now(datetime.timezone.utc)
    snapshot = {
        "bootId": pathlib.Path("/proc/sys/kernel/random/boot_id").read_text().strip(),
        "capturedAt": started.isoformat(),
        "sessions": read_sessions(),
    }
    fd, temporary = tempfile.mkstemp(prefix="session-stats.", dir=directory)
    try:
        with os.fdopen(fd, "w") as report:
            json.dump(snapshot, report, separators=(",", ":"))
            os.fchmod(report.fileno(), 0o644)
        os.replace(temporary, directory / "session-stats.json")
    finally:
        pathlib.Path(temporary).unlink(missing_ok=True)


if __name__ == "__main__":
    main()
