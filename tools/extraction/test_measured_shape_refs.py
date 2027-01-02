"""Guards for the collision references taken from measured collision grids."""
import copy
import json
from pathlib import Path
import tempfile
import unittest

import shape_extractor as shapes


class MeasuredReferenceTests(unittest.TestCase):
    def setUp(self) -> None:
        self.pool = {'_provenance': {'protocol': 1}, 'shapes': [[], [[0.0, 0.0, 0.0, 1.0, 1.0, 1.0]]]}
        self.refs = {'_provenance': {'protocol': 1, 'unmatched_blocks': ['flower', 'slab']}, 'collision': {'minecraft:stone': [1]}}
        self.blocks = {'blocks': [{'name': 'minecraft:flower', 'min_state': 0, 'max_state': 0}, {'name': 'minecraft:slab', 'min_state': 1, 'max_state': 2}, {'name': 'minecraft:stone', 'min_state': 3, 'max_state': 3}]}
        self.native = {'schema': 1, 'cell_order': '(x * y_size + y) * z_size + z', 'states': {'0': 0, '1': 1, '2': 2, '3': 2}, 'groups': [
            {'canonical_full_block': False, 'planes': [[0.0], [0.0], [0.0]], 'cells': [], 'boxes': []},
            {'canonical_full_block': False, 'planes': [[0, 1], [0, .5, 1], [0, 1]], 'cells': [0], 'boxes': [[0, 0, 0, 1, .5, 1]]},
            {'canonical_full_block': True, 'planes': [[0, 1], [0, 1], [0, 1]], 'cells': [0], 'boxes': [[0, 0, 0, 1, 1, 1]]},
        ]}

    def fold(self) -> tuple[dict, dict, list[str]]:
        return shapes._fold_measured_refs(self.pool, self.refs, self.blocks, self.native)

    def test_missing_blocks_take_the_measured_boxes_and_keep_existing_references(self) -> None:
        before = copy.deepcopy((self.pool, self.refs))
        pool, refs, missing = self.fold()
        self.assertEqual({'minecraft:flower': [0], 'minecraft:slab': [2, 1], 'minecraft:stone': [1]}, refs['collision'])
        self.assertEqual(['minecraft:stone', 'minecraft:flower', 'minecraft:slab'], list(refs['collision']))
        self.assertEqual(self.pool['shapes'] + [[[0.0, 0.0, 0.0, 1.0, 0.5, 1.0]]], pool['shapes'])
        self.assertEqual(['minecraft:flower', 'minecraft:slab'], missing)
        self.assertEqual([], refs['_provenance']['unmatched_blocks'])
        self.assertEqual(before, (self.pool, self.refs))

    def test_missing_measured_state_is_rejected(self) -> None:
        self.blocks['blocks'][1]['max_state'] = 4
        with self.assertRaisesRegex(ValueError, 'state ids'):
            self.fold()

    def test_stale_unmatched_list_is_rejected(self) -> None:
        self.refs['_provenance']['unmatched_blocks'] = ['flower']
        with self.assertRaisesRegex(ValueError, 'unmatched block list'):
            self.fold()

    def test_check_finds_a_changed_reference(self) -> None:
        self.native['_provenance'] = {'protocol': 1, 'measurement_sha256': 'x'}
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory) / '1'
            root.mkdir()
            for name, document in (('shapes', self.pool), ('block-shape-refs', self.refs), ('blocks', self.blocks), ('block-collision-grids', self.native)):
                (root / (name + '.json')).write_text(json.dumps(document), encoding='utf-8')
            shapes.supplement_measured_refs(Path(directory), 1, check=False)
            shapes.supplement_measured_refs(Path(directory), 1, check=True)
            path = root / 'block-shape-refs.json'
            document = json.loads(path.read_text(encoding='utf-8'))
            document['collision']['minecraft:slab'] = [1, 1]
            path.write_text(json.dumps(document, indent=2) + '\n', encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'differ'):
                shapes.supplement_measured_refs(Path(directory), 1, check=True)


if __name__ == '__main__':
    unittest.main()
