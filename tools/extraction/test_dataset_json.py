"""Keep every value while packing the dataset tables into shared lines."""

import json
import unittest

import dataset_json


class DatasetJsonTests(unittest.TestCase):
    def test_values_and_key_order_survive(self) -> None:
        document = {"z": [1, 2.5, -0.0, 1e-7, None, True, "a, b: [c]\\n"], "a": {"empty": [], "none": {}, "text": "\u00e9"}, "rows": [[index, index / 3] for index in range(500)]}
        for width in (1, 20, 400):
            self.assertEqual(json.dumps(document), json.dumps(json.loads(dataset_json.dumps(document, width))))

    def test_small_documents_stay_on_one_line(self) -> None:
        self.assertEqual('{"schema": 1, "items": [1, 2]}\n', dataset_json.dumps({"schema": 1, "items": [1, 2]}))

    def test_short_members_share_lines_and_long_members_stand_alone(self) -> None:
        expected = '{\n  "a": 1, "b": 2,\n  "c": [\n    10, 20, 30,\n    40, 50\n  ],\n  "d": 3\n}\n'
        self.assertEqual(expected, dataset_json.dumps({"a": 1, "b": 2, "c": [10, 20, 30, 40, 50], "d": 3}, 18))

    def test_lines_respect_the_width(self) -> None:
        text = dataset_json.dumps({"rows": [[index, index + 1] for index in range(2000)]})
        self.assertLessEqual(max(map(len, text.splitlines())), dataset_json.LINE_WIDTH)
        self.assertLess(text.count("\n"), 100)

    def test_a_reread_document_renders_the_same_text(self) -> None:
        text = dataset_json.dumps({1: tuple(range(300)), "rows": [(index, (0.1, "x")) for index in range(300)]})
        self.assertEqual(text, dataset_json.dumps(json.loads(text)))

    def test_nonfinite_numbers_are_rejected(self) -> None:
        with self.assertRaises(ValueError):
            dataset_json.dumps({"value": float("nan")})


if __name__ == "__main__":
    unittest.main()
