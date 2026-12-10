#!/usr/bin/env python3
"""Convert QCScli's read-only devcon inventory to agent topology JSON."""

import argparse
import json
import re
import sys

ROW = re.compile(r"^\s*\d+\s+([0-9a-f]{2}:[0-9a-f]{2})(?:\.([0-9a-f]{1,2}))?\s+"
                 r"(Adapter|Port|L2NIC|iSCSI|FCoE)\s*(.*?)\s*$", re.IGNORECASE)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--domain", default="0000", help="PCI domain used by the QCS inventory")
    args = parser.parse_args()
    if not re.fullmatch(r"[0-9a-fA-F]{4}", args.domain):
        parser.error("--domain must have four hex digits")

    entries = {}
    board = None
    port = None
    for line in sys.stdin:
        match = ROW.fullmatch(line.strip("\r\n"))
        if not match:
            continue
        slot, function, kind, label = match.groups()
        slot = slot.lower()
        kind = kind.lower()
        if kind == "adapter":
            board = (slot, label)
            port = None
        elif kind == "port":
            number = re.fullmatch(r"-+Port\s*(\d+)", label, re.IGNORECASE)
            port = "Port " + number[1] if number else None
        elif board and board[0] == slot and port and function and int(function, 16) <= 7:
            address = f"{args.domain.lower()}:{slot}.{int(function, 16):x}"
            placement = {"cardLabel": board[1], "physicalPort": port, "source": "QCS CLI"}
            if entries.setdefault(address, placement) != placement:
                parser.error(f"conflicting topology entries for {address}")

    if not entries:
        parser.error("no physical port assignments were found")
    json.dump(entries, sys.stdout, indent=2)
    print()


if __name__ == "__main__":
    main()
