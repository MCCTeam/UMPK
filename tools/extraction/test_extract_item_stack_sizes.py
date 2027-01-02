import json
from pathlib import Path
import tempfile
import unittest

from extract_item_stack_sizes import canonical_sizes, fold_aliases, group_releases, read_reports

CATALOG = [
    {"name": "1.12.2", "protocol": 340, "dataset": "340", "identity": "legacy"},
    {"name": "26.3", "protocol": 777, "dataset": "777", "identity": "flat"},
    {"name": "26.4", "protocol": 778, "dataset": "778", "identity": "flat"},
    {"name": "26.4.1", "protocol": 779, "dataset": "778", "identity": "flat"},
]


def report(version: str, protocol: int, status: str = "complete") -> dict:
    return {"version": version, "protocol": protocol, "status": status}


class ItemStackSizeExtractionTests(unittest.TestCase):
    def test_keeps_only_sorted_items_that_do_not_stack_to_64(self):
        native = {"minecraft:stone": 64, "minecraft:snowball": 16, "minecraft:bow": 1}
        result = canonical_sizes(native, set(native))
        self.assertEqual([("minecraft:bow", 1), ("minecraft:snowball", 16)], list(result.items()))

    def test_rejects_missing_and_unknown_items(self):
        for names in ({"minecraft:stone", "minecraft:missing"}, set()):
            with self.subTest(names=names), self.assertRaisesRegex(ValueError, "every registered item"):
                canonical_sizes({"minecraft:stone": 64}, names)

    def test_rejects_invalid_sizes(self):
        for size in (0, 100, 16.0, True, "16", None):
            with self.subTest(size=size), self.assertRaisesRegex(ValueError, "Invalid native stack size"):
                canonical_sizes({"minecraft:stone": size}, {"minecraft:stone"})

    def test_rejects_releases_that_disagree(self):
        self.assertEqual({"minecraft:bow": 1}, fold_aliases([{"minecraft:bow": 1}, {"minecraft:bow": 1}]))
        for rows in ([], [{"minecraft:bow": 1}, {}]):
            with self.subTest(rows=rows), self.assertRaises(ValueError):
                fold_aliases(rows)

    def test_groups_every_release_of_a_shared_dataset(self):
        groups = group_releases(CATALOG, [report("26.4", 778), report("26.4.1", 779)])
        self.assertEqual(["26.4", "26.4.1"], [row["version"] for row in groups["778"]])

    def test_rejects_partial_duplicate_failed_and_legacy_reports(self):
        for reports in ([report("26.4", 778)], [report("26.3", 777)] * 2, [report("26.3", 777, "failed")],
                        [report("26.3", 778)], [report("1.12.2", 340)], [report("9.9", 777)]):
            with self.subTest(reports=reports), self.assertRaises(ValueError):
                group_releases(CATALOG, reports)

    def test_reads_reports_only_with_maintained_tools_and_unchanged_output(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            (root / "26.3").mkdir()
            (root / "26.3/stack-sizes-server.json").write_text('{"items":{}}')
            (root / "measurement-tools.json").write_text('{"tool": "a"}')
            row = report("26.3", 777) | {"measurement_sha256": "0" * 64}
            (root / "results.json").write_text(json.dumps([row]))
            with self.assertRaisesRegex(ValueError, "measurement tools differ"):
                read_reports(root, {"tool": "b"})
            with self.assertRaisesRegex(ValueError, "native report changed"):
                read_reports(root, {"tool": "a"})


if __name__ == "__main__":
    unittest.main()
