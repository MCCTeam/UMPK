"""Fold native item stack size measurements into canonical datasets that list only the items that do not stack to 64."""

import argparse
from collections import defaultdict
import hashlib
import json
from pathlib import Path

import dataset_json
from measure_item_stack_sizes import tool_hashes
from measure_legacy_targeting import sha256

DEFAULT_SIZE = 64
MEASUREMENT_FIELDS = ("version", "mapping_source", "client_sha256", "server_sha256", "measurement_sha256", "binding_sources_sha256")


def canonical_sizes(native: dict, names: set[str]) -> dict[str, int]:
    if set(native) != names:
        raise ValueError("Native stack sizes must cover every registered item exactly once")
    for name, size in native.items():
        if type(size) is not int or not 1 <= size <= 99:
            raise ValueError(f"Invalid native stack size for {name}")
    return {name: size for name, size in sorted(native.items()) if size != DEFAULT_SIZE}


def fold_aliases(rows: list[dict]) -> dict:
    if not rows or any(row != rows[0] for row in rows[1:]):
        raise ValueError("Native stack sizes differ across releases that share a dataset")
    return rows[0]


def group_releases(catalog: list[dict], reports: list[dict]) -> dict[str, list[dict]]:
    """Group complete reports by dataset directory. A dataset is accepted only with every one of its releases."""
    known = {entry["name"]: entry for entry in catalog if entry["identity"] == "flat"}
    groups = defaultdict(list)
    for report in reports:
        entry = known.get(report["version"])
        if entry is None or entry["protocol"] != report["protocol"] or report["status"] != "complete":
            raise ValueError(f"Unknown or incomplete native report: {report['version']}")
        groups[entry["dataset"]].append(report)
    for dataset, rows in groups.items():
        if sorted(row["version"] for row in rows) != sorted(name for name, entry in known.items() if entry["dataset"] == dataset):
            raise ValueError(f"Missing or duplicate native release reports for dataset {dataset}")
    return dict(groups)


def read_reports(root: Path, tools: dict[str, str]) -> list[dict]:
    recorded = json.loads((root / "measurement-tools.json").read_text())
    if recorded != tools:
        raise ValueError("The measurement tools differ from the maintained sources")
    reports = json.loads((root / "results.json").read_text())
    for report in reports:
        raw = (root / report["version"] / "stack-sizes-server.json").read_bytes()
        if hashlib.sha256(raw).hexdigest() != report.get("measurement_sha256"):
            raise ValueError(f"The native report changed for {report['version']}")
        report["sizes"] = json.loads(raw)["items"]
    return reports


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--measurements", type=Path, required=True, nargs="+")
    parser.add_argument("--official", type=Path, required=True)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--out", type=Path, help="Defaults to the dataset root")
    args = parser.parse_args()
    tools = tool_hashes()
    reports = [report for root in args.measurements for report in read_reports(root, tools)]
    catalog = json.loads((args.data / "versions.json").read_text())["versions"]
    order = [entry["name"] for entry in catalog]
    for dataset, rows in sorted(group_releases(catalog, reports).items(), key=lambda group: int(group[0])):
        rows.sort(key=lambda row: order.index(row["version"]))
        for row in rows:
            for side in ("client", "server"):
                if sha256(args.official / "downloads" / row["version"] / (side + ".jar")) != row[side + "_sha256"]:
                    raise ValueError(f"The measured {side} artifact changed for {row['version']}")
        names = {item["name"] for item in json.loads((args.data / dataset / "items.json").read_text())["entries"]}
        items = fold_aliases([canonical_sizes(row["sizes"], names) for row in rows])
        provenance = {
            "kind": "extracted",
            "tool": "tools/extraction/shape-extractor/StackSizeDump.java",
            "tool_sha256": tools["StackSizeDump.java"],
            "measurements": [{field: row[field] for field in MEASUREMENT_FIELDS if field in row} for row in rows],
            "note": "Default maximum stack size of every registered item, read through the native item accessor and checked against its default stack. Client and server results are equal. Items that are not listed have the default size.",
        }
        output = (args.out or args.data) / dataset / "item-stack-sizes.json"
        output.parent.mkdir(parents=True, exist_ok=True)
        output.write_text(dataset_json.dumps({"_provenance": provenance, "schema": 1, "default": DEFAULT_SIZE, "item_count": len(names), "items": items}))
        print(f"{dataset}: {len(names)} items, {len(items)} not {DEFAULT_SIZE} ({', '.join(row['version'] for row in rows)})")


if __name__ == "__main__":
    main()
