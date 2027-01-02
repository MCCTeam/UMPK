#!/usr/bin/env python3
"""Print the number of blocks and the digest that BlockReportTests expects for one official block report.

The digest covers every block in state order: its id, its first, last and default state, and each property with its values in order. Run the server's data generator with --reports to get reports/blocks.json.
"""
import argparse
import hashlib
import json


def describe(name, block):
    states = [state["id"] for state in block["states"]]
    default = next(state["id"] for state in block["states"] if state.get("default"))
    properties = block.get("properties", {})
    values = "".join(f" {key}={','.join(properties[key])}" for key in sorted(properties))
    return min(states), f"{name} {min(states)} {max(states)} {default}{values}\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("report", help="path of reports/blocks.json")
    with open(parser.parse_args().report, encoding="utf-8") as file:
        rows = sorted(describe(name, block) for name, block in json.load(file).items())

    print(len(rows), hashlib.sha256("".join(text for _, text in rows).encode()).hexdigest().upper())


if __name__ == "__main__":
    main()
