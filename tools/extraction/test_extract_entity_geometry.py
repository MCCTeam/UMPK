"""Keep native transition phases and incomplete geometry evidence distinct."""

import copy
import gzip
import json
from pathlib import Path
import unittest

from extract_entity_geometry import legacy_villager_profile, villager_profile


class VillagerGeometryExtractionTests(unittest.TestCase):
    def setUp(self) -> None:
        path = Path(__file__).parent / "tests/fixtures/villager-box-transitions-1.14.4.json"
        self.raw = json.loads(path.read_text(encoding="utf-8"))

    @staticmethod
    def classic_native() -> dict:
        path = Path(__file__).parents[2] / "tests/Umpk.Client.Tests/Fixtures/ClassicVillagerGeometry.native.json.gz"
        return json.loads(gzip.decompress(path.read_bytes()))["cases"][0]

    def test_classic_signed_age_defers_refresh_until_the_living_phase(self) -> None:
        profile = legacy_villager_profile(self.classic_native())
        self.assertEqual([12, "negative_byte", 128, 0], profile["selector"])
        self.assertEqual("living_tick", profile["refresh_timing"])
        self.assertEqual(32, profile["required_loaded_radius"])
        self.assertEqual("retain_minimum", profile["refresh"])
        self.assertEqual([[0, 0, .6, 1.8, False, True], [1, 0, .3, .9, False, True]], profile["variants"])

    def test_classic_incomplete_or_changed_native_phases_are_rejected(self) -> None:
        for defect in ("predicate", "duplicate-predicate", "missing-predicate", "missing-phase", "duplicate-phase", "metadata-resize", "position-before-phase", "phase-bounds", "position-after-phase", "default", "dimension"):
            with self.subTest(defect=defect):
                raw = self.classic_native()
                if defect == "predicate": raw["predicates"][0]["child"] = False
                if defect == "duplicate-predicate": raw["predicates"][0] = raw["predicates"][1]
                if defect == "missing-predicate": raw["predicates"].pop()
                if defect == "missing-phase": raw["rows"].pop()
                if defect == "duplicate-phase": raw["rows"][0] = raw["rows"][1]
                if defect == "metadata-resize": raw["rows"][0]["after_metadata_size"] = [.6, 1.8]
                if defect == "position-before-phase": raw["rows"][0]["before_phase_position"][0] += .1
                if defect == "phase-bounds": raw["rows"][0]["after_phase"][0] += .1
                if defect == "position-after-phase": raw["rows"][0]["after_position"][0] += .1
                if defect == "default": raw["metadata_default"] = -1
                if defect == "dimension": raw["rows"][0]["after_phase_size"][0] += .1
                with self.assertRaises(ValueError):
                    legacy_villager_profile(raw)

    def test_living_scale_source_distinguishes_age_and_attribute_scaling(self) -> None:
        from extract_entity_geometry import living_scale_attribute

        self.assertEqual("", living_scale_attribute("public float getScale() { return this.isBaby() ? 0.5F : 1.0F; }"))
        self.assertEqual("minecraft:scale", living_scale_attribute("public final float getScale() { AttributeMap attributes = this.getAttributes(); return attributes == null ? 1.0F : this.sanitizeScale((float)attributes.getValue(Attributes.SCALE)); }"))
        self.assertEqual("minecraft:scale", living_scale_attribute("public float getScale() { return (float)this.getAttributeValue(Attributes.SCALE); }"))
        with self.assertRaises(ValueError):
            living_scale_attribute("public float getScale() { return unknownScale(); }")

    def test_role_geometry_keeps_the_source_backed_scale_contract(self) -> None:
        from extract_entity_geometry import role_profile

        for entity in ("minecraft:cat", "minecraft:iron_golem"):
            raw = self.role_native(entity)
            original = role_profile(raw)
            scaled = role_profile(raw, scale_attribute="minecraft:scale")
            self.assertEqual("minecraft:scale", scaled.pop("scale_attribute"))
            original.pop("scale_attribute")
            self.assertEqual(original, scaled)
            with self.assertRaises(ValueError):
                role_profile(raw, scale_attribute="minecraft:missing")

    def test_role_aliases_cannot_hide_different_scale_contracts(self) -> None:
        from extract_entity_geometry import group_roles

        original = {"version": "first", "protocol": 777, "entity": "minecraft:cat", "raw": self.role_native("minecraft:cat"), "scale_attribute": ""}
        other = copy.deepcopy(original)
        other.update(version="second", scale_attribute="minecraft:scale")
        with self.assertRaises(ValueError):
            group_roles([original, other])

    def test_mapped_fixture_does_not_require_obfuscated_pose_field_names(self) -> None:
        from extract_entity_geometry import role_fixture

        raw = self.role_native("minecraft:cat")
        raw.pop("pose_constants")
        receipt = {"version": "1.14.4", "protocol": 498, "entity": "minecraft:cat", "measurement_sha256": "measurement", "client_sha256": "client", "server_sha256": "server"}
        fixture = role_fixture([{"version": "1.14.4", "protocol": 498, "entity": "minecraft:cat", "raw": raw, "receipt": receipt}])
        self.assertEqual(raw["poses"], fixture["cases"][0]["poses"])
        self.assertNotIn("pose_constants", fixture["cases"][0])

    def test_compressed_role_fixture_has_no_clock_or_filename_metadata(self) -> None:
        import gzip
        from extract_entity_geometry import fixture_bytes

        fixture = {"schema": 1, "releases": [], "cases": []}
        first = fixture_bytes(fixture, compressed=True)
        self.assertEqual(first, fixture_bytes(fixture, compressed=True))
        self.assertEqual(bytes(4), first[4:8])
        self.assertEqual(255, first[9])
        self.assertEqual(fixture, json.loads(gzip.decompress(first)))
        self.assertEqual(fixture, json.loads(fixture_bytes(fixture, compressed=False)))

    def role_native(self, entity: str) -> dict:
        path = Path(__file__).parents[2] / "tests/Umpk.Client.Tests/Fixtures/EntityRoleGeometry.native.json.gz"
        fixture = json.loads(gzip.decompress(path.read_bytes()))
        release = next(row for row in fixture["releases"] if row["entity"] == entity)
        return fixture["cases"][release["case"]]

    def test_horse_role_keeps_native_width_and_baby_height(self) -> None:
        from extract_entity_geometry import role_profile

        profile = role_profile(self.role_native("minecraft:horse"))
        self.assertEqual([14, "boolean", 1, 0], profile["selector"])
        self.assertIn([0, 0, 1.3964844, 1.6, False, True], profile["variants"])
        self.assertIn([1, 0, .6982422, .8, False, True], profile["variants"])

    def test_cat_role_keeps_age_and_sleeping_dimensions(self) -> None:
        from extract_entity_geometry import role_profile

        profile = role_profile(self.role_native("minecraft:cat"))
        self.assertEqual([14, "boolean", 1, 0], profile["selector"])
        self.assertIn([1, 0, .3, .35, False, True], profile["variants"])
        self.assertIn([0, 2, .2, .2, True, True], profile["variants"])

    def test_golem_pose_geometry_has_no_dummy_age_axis(self) -> None:
        from extract_entity_geometry import role_profile

        profile = role_profile(self.role_native("minecraft:iron_golem"))
        self.assertEqual([-1, "none", 0, 0], profile["selector"])
        self.assertEqual(7, len(profile["variants"]))
        self.assertIn([0, 0, 1.4, 2.7, False, True], profile["variants"])
        self.assertIn([0, 2, .2, .2, True, True], profile["variants"])

    def test_pose_only_role_rejects_age_mutation_and_incomplete_callbacks(self) -> None:
        from extract_entity_geometry import role_profile

        for defect in ("selector", "default", "age", "age-size", "age-callback", "missing", "duplicate", "pose", "blocking"):
            with self.subTest(defect=defect):
                raw = self.role_native("minecraft:iron_golem")
                if defect == "selector": raw["metadata_index"] = 14
                if defect == "default": raw["metadata_default"] = False
                if defect == "age": raw["rows"][0]["to_age"] = 1
                if defect == "age-size": raw["rows"][0]["age_size"][0] += .1
                if defect == "age-callback": raw["rows"][0]["after_age_sync"][0] += .1
                if defect == "missing": raw["rows"].pop()
                if defect == "duplicate": raw["rows"].append(copy.deepcopy(raw["rows"][0]))
                if defect == "pose": raw["poses"][1] = "UNKNOWN"
                if defect == "blocking": raw["blocks_building"] = False
                with self.assertRaises(ValueError):
                    role_profile(raw)

    def test_role_groups_keep_distinct_entities_and_reject_duplicate_or_unequal_aliases(self) -> None:
        from extract_entity_geometry import group_roles

        records = [{"version": "1.14", "protocol": 477, "entity": entity, "raw": self.role_native(entity)} for entity in ("minecraft:cat", "minecraft:iron_golem")]
        self.assertEqual(2, len(group_roles(records)[477]))
        with self.assertRaises(ValueError):
            group_roles([records[0], records[0]])
        alias = copy.deepcopy(records[1])
        alias["version"] = "alias"
        alias["raw"]["rows"].pop()
        with self.assertRaises(ValueError):
            group_roles([records[1], alias])

    def test_role_fixture_keeps_each_entity_and_measurement_receipt(self) -> None:
        from extract_entity_geometry import role_fixture

        records = [{"version": "1.14", "protocol": 477, "entity": entity, "raw": self.role_native(entity), "receipt": {"version": "1.14", "protocol": 477, "entity": entity, "measurement_sha256": entity, "client_sha256": "client", "server_sha256": "server"}} for entity in ("minecraft:cat", "minecraft:iron_golem")]
        fixture = role_fixture(records)
        self.assertEqual(2, len(fixture["cases"]))
        self.assertEqual(["minecraft:cat", "minecraft:iron_golem"], [row["measurement_sha256"] for row in fixture["releases"]])

    def test_equal_legacy_aliases_share_a_fixture_case_and_keep_both_receipts(self) -> None:
        from extract_entity_geometry import legacy_fixture

        path = Path(__file__).parent / "tests/fixtures/villager-box-transitions-1.11.json"
        raw = json.loads(path.read_text(encoding="utf-8"))
        records = [{"version": version, "protocol": 316, "raw": copy.deepcopy(raw), "receipt": {"measurement_sha256": version, "client_sha256": "client-" + version, "server_sha256": "server-" + version}} for version in ("1.11.1", "1.11.2")]
        fixture = legacy_fixture(records)
        self.assertEqual(1, len(fixture["cases"]))
        self.assertEqual(["1.11.1", "1.11.2"], [row["version"] for row in fixture["releases"]])
        self.assertEqual([0, 0], [row["case"] for row in fixture["releases"]])
        self.assertEqual(["1.11.1", "1.11.2"], [row["measurement_sha256"] for row in fixture["releases"]])

    def test_unequal_legacy_aliases_and_duplicate_releases_are_rejected(self) -> None:
        from extract_entity_geometry import group_legacy

        path = Path(__file__).parent / "tests/fixtures/villager-box-transitions-1.11.json"
        raw = json.loads(path.read_text(encoding="utf-8"))
        records = [{"version": version, "protocol": 316, "raw": copy.deepcopy(raw)} for version in ("1.11.1", "1.11.2")]
        self.assertEqual(2, len(group_legacy(records)[316]))
        with self.assertRaises(ValueError):
            group_legacy([records[0], records[0]])
        other = Path(__file__).parent / "tests/fixtures/villager-box-transitions-1.10.2.json"
        records[1]["raw"] = json.loads(other.read_text(encoding="utf-8"))
        with self.assertRaises(ValueError):
            group_legacy(records)

    def test_legacy_1_9_uses_index_eleven_and_retains_the_box_minimum(self) -> None:
        path = Path(__file__).parent / "tests/fixtures/villager-box-transitions-1.9.json"
        profile = legacy_villager_profile(json.loads(path.read_text(encoding="utf-8")))
        self.assertEqual([11, "boolean", 1, 0], profile["selector"])
        self.assertEqual("retain_minimum", profile["refresh"])
        self.assertEqual(-1, profile["pose_index"])

    def early_pose_native(self) -> dict:
        path = Path(__file__).parents[2] / "tests/Umpk.Client.Tests/Fixtures/LegacyVillagerGeometry.native.json.gz"
        fixture = json.loads(gzip.decompress(path.read_bytes()))
        release = next(row for row in fixture["releases"] if row["version"] == "1.14")
        return fixture["cases"][release["case"]]

    def test_unmapped_1_14_retains_native_pose_and_age_callbacks(self) -> None:
        profile = legacy_villager_profile(self.early_pose_native())
        self.assertEqual([14, "boolean", 1, 0], profile["selector"])
        self.assertEqual(6, profile["pose_index"])
        self.assertEqual("retain_minimum_on_growth", profile["refresh"])
        self.assertEqual(14, len(profile["variants"]))
        self.assertIn([1, 2, .2, .2, True, True], profile["variants"])
        self.assertIn([0, 7, .6, 1.95, False, True], profile["variants"])

    def test_unmapped_pose_evidence_requires_known_defaults_and_flags(self) -> None:
        for field, value in [("metadata_default", True), ("pose_index", 5), ("pose_index", 6.0), ("blocks_building", False)]:
            with self.subTest(field=field):
                raw = self.early_pose_native()
                raw[field] = value
                with self.assertRaises(ValueError):
                    legacy_villager_profile(raw)

    def test_legacy_shrinking_also_retains_the_minimum(self) -> None:
        path = Path(__file__).parent / "tests/fixtures/villager-box-transitions-1.10.2.json"
        profile = legacy_villager_profile(json.loads(path.read_text(encoding="utf-8")))
        self.assertEqual("retain_minimum", profile["refresh"])
        self.assertEqual(-1, profile["pose_index"])

    def test_legacy_1_11_shrinking_recenters_but_growth_retains_the_minimum(self) -> None:
        path = Path(__file__).parent / "tests/fixtures/villager-box-transitions-1.11.json"
        profile = legacy_villager_profile(json.loads(path.read_text(encoding="utf-8")))
        self.assertEqual("retain_minimum_on_growth", profile["refresh"])
        self.assertEqual([12, "boolean", 1, 0], profile["selector"])
        self.assertEqual(-1, profile["pose_index"])

    def test_incomplete_or_invalid_legacy_measurements_are_rejected(self) -> None:
        path = Path(__file__).parent / "tests/fixtures/villager-box-transitions-1.11.json"
        for defect in ("empty", "missing", "duplicate", "indices", "position", "callback", "metadata", "blocking"):
            with self.subTest(defect=defect):
                raw = json.loads(path.read_text(encoding="utf-8"))
                if defect == "empty": raw["positions"] = []; raw["rows"] = []
                if defect == "missing": raw["rows"].pop()
                if defect == "duplicate": raw["rows"].append(copy.deepcopy(raw["rows"][0]))
                if defect == "indices": raw["rows"][0]["from"] = False
                if defect == "position": raw["positions"][0][0] = float("nan")
                if defect == "callback": raw["rows"][0]["after_sync"][0] += .01
                if defect == "metadata": raw["metadata_index"] = -1
                if defect == "blocking": raw["blocks_building"] = False
                with self.assertRaises(ValueError):
                    legacy_villager_profile(raw)

    def test_native_growth_retains_the_minimum_until_position_is_reapplied(self) -> None:
        profile = villager_profile(self.raw, scale_attribute="")
        self.assertEqual("retain_minimum_on_growth", profile["refresh"])
        self.assertEqual([14, "boolean", 1, 0], profile["selector"])
        self.assertEqual(6, profile["pose_index"])
        self.assertEqual([[0, 0, .6, 1.95, False, True], [0, 2, .2, .2, True, True], [1, 0, .3, .975, False, True], [1, 2, .2, .2, True, True]], profile["variants"])

    def test_incomplete_or_inconsistent_native_phases_are_rejected(self) -> None:
        for defect in ("missing", "duplicate", "dimension", "callback", "position", "pose", "metadata"):
            with self.subTest(defect=defect):
                raw = copy.deepcopy(self.raw)
                if defect == "missing": raw["rows"].pop()
                if defect == "duplicate": raw["rows"].append(copy.deepcopy(raw["rows"][0]))
                if defect == "dimension": raw["rows"][0]["to_size"][0] = .7
                if defect == "callback": raw["rows"][0]["after_pose_sync"][0] += .01
                if defect == "position": raw["rows"][0]["after_position"][0] += .01
                if defect == "pose": raw["poses"][1] = "UNRECOGNIZED"
                if defect == "metadata": raw["metadata_index"] = -1
                with self.assertRaises(ValueError):
                    villager_profile(raw, scale_attribute="")



class GeometryArtifactStreamingTests(unittest.TestCase):
    """Exercise importer validation with tiny controlled archives, not a native campaign."""

    def setUp(self) -> None:
        import hashlib
        import tempfile
        import zipfile

        self.directory = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.measurement = self.directory / "measurement"
        self.measurement.mkdir()
        self.official = self.directory / "official"
        self.downloads = self.official / "downloads/1.10.2"
        self.downloads.mkdir(parents=True)
        self.client = self.downloads / "client.jar"
        with zipfile.ZipFile(self.client, "w") as archive:
            archive.writestr("controlled/Actor.class", b"unchanged-class")
        self.server = self.downloads / "server.jar"
        self.server.write_bytes(b"controlled-server-artifact")
        self.preserved = self.directory / "client-unsigned.jar"
        self.preserved.write_bytes(self.client.read_bytes())
        self.raw = json.loads((Path(__file__).parent / "tests/fixtures/villager-box-transitions-1.10.2.json").read_text(encoding="utf-8"))
        self.raw["origins"] = {"controlled.Actor": str(self.preserved)}
        geometry = self.measurement / "geometry.json"
        geometry.write_text(json.dumps(self.raw), encoding="utf-8")
        self.metadata = {"downloads": {side: {"sha1": hashlib.sha1(path.read_bytes()).hexdigest()} for side, path in (("client", self.client), ("server", self.server))}}
        self.receipt = {"version": "1.10.2", "protocol": 210, "status": "complete", "measurement_sha256": hashlib.sha256(geometry.read_bytes()).hexdigest(), "client_sha256": hashlib.sha256(self.client.read_bytes()).hexdigest(), "server_sha256": hashlib.sha256(self.server.read_bytes()).hexdigest(), "sources_sha256": {}, "preservation": {"unsigned_jar_sha256": hashlib.sha256(self.preserved.read_bytes()).hexdigest(), "unchanged_class_files": 1}}
        self.write_receipts()

    def write_receipts(self) -> None:
        (self.downloads / "version.json").write_text(json.dumps(self.metadata), encoding="utf-8")
        (self.measurement / "result.json").write_text(json.dumps(self.receipt), encoding="utf-8")

    def read(self) -> dict:
        from extract_entity_geometry import read_legacy

        return read_legacy(self.measurement, self.official, [{"name": "1.10.2", "protocol": 210}])

    def test_complete_record_preserves_every_returned_value(self) -> None:
        self.assertEqual({"version": "1.10.2", "protocol": 210, "raw": self.raw, "receipt": self.receipt}, self.read())

    def test_complete_record_does_not_require_contiguous_artifact_buffers(self) -> None:
        from unittest.mock import patch

        with patch.object(Path, "read_bytes", side_effect=AssertionError("Whole-file artifact buffers are forbidden in this test")):
            self.assertEqual({"version": "1.10.2", "protocol": 210, "raw": self.raw, "receipt": self.receipt}, self.read())

    def test_each_official_artifact_hash_still_rejects_corruption(self) -> None:
        for side in ("client", "server"):
            for algorithm in ("sha1", "sha256"):
                with self.subTest(side=side, algorithm=algorithm):
                    metadata, receipt = copy.deepcopy(self.metadata), copy.deepcopy(self.receipt)
                    try:
                        if algorithm == "sha1":
                            self.metadata["downloads"][side]["sha1"] = "0" * 40
                        else:
                            self.receipt[side + "_sha256"] = "0" * 64
                        self.write_receipts()
                        with self.assertRaisesRegex(ValueError, f"^Official {side} artifact mismatch: 1[.]10[.]2$"):
                            self.read()
                    finally:
                        self.metadata, self.receipt = metadata, receipt
                        self.write_receipts()

    def test_preserved_class_bytes_are_still_compared(self) -> None:
        import hashlib
        import zipfile

        with zipfile.ZipFile(self.preserved, "w") as archive:
            archive.writestr("controlled/Actor.class", b"changed-class")
        self.receipt["preservation"]["unsigned_jar_sha256"] = hashlib.sha256(self.preserved.read_bytes()).hexdigest()
        self.write_receipts()
        with self.assertRaisesRegex(ValueError, "^Original geometry client class preservation failed$"):
            self.read()


class GeometryOwnedFileCacheTests(unittest.TestCase):
    def setUp(self) -> None:
        from tempfile import TemporaryDirectory
        self.directory = Path(self.enterContext(TemporaryDirectory()))
        self.path = self.directory / "artifact.bin"
        self.payload = bytes(range(256)) * 32
        self.path.write_bytes(self.payload)

    def test_both_streamed_algorithms_preserve_independent_known_bytes(self) -> None:
        import hashlib
        from unittest.mock import patch
        from extract_entity_geometry import sha
        for payload in (b"", b"abc", self.payload):
            self.path.write_bytes(payload)
            for algorithm in ("sha1", "sha256"):
                with self.subTest(algorithm=algorithm, bytes=len(payload)):
                    expected = getattr(hashlib, algorithm)(payload).hexdigest()
                    with patch.object(Path, "read_bytes", side_effect=AssertionError("Whole-file reads are forbidden")):
                        self.assertEqual(expected, sha(self.path, algorithm))
                    self.assertEqual(payload, self.path.read_bytes())

    def test_cache_advice_uses_only_the_owned_open_file_descriptor(self) -> None:
        import os
        from unittest.mock import patch
        from extract_entity_geometry import sha
        original = self.path.stat()
        unrelated = self.directory / "unrelated.bin"
        unrelated.write_bytes(b"unrelated")
        observed = []
        with unrelated.open("rb") as other:
            def advise(fd, offset, length, advice):
                stat = os.fstat(fd)
                self.assertEqual((original.st_dev, original.st_ino), (stat.st_dev, stat.st_ino))
                self.assertNotEqual(other.fileno(), fd)
                self.assertEqual((0, 0, os.POSIX_FADV_DONTNEED), (offset, length, advice))
                observed.append(fd)
            with patch.object(os, "posix_fadvise", side_effect=advise):
                sha(self.path)
            self.assertEqual(1, len(observed))
            with self.assertRaises(OSError):
                os.fstat(observed[0])
            self.assertEqual(b"unrelated", other.read())

    def test_missing_platform_advice_keeps_the_digest_contract(self) -> None:
        import os
        import hashlib
        from unittest.mock import patch
        from extract_entity_geometry import sha
        with patch.object(os, "posix_fadvise", None):
            self.assertEqual(hashlib.sha256(self.payload).hexdigest(), sha(self.path))

    def test_advice_io_failure_is_not_hidden_as_a_successful_digest(self) -> None:
        import errno
        import os
        from unittest.mock import patch
        from extract_entity_geometry import sha
        error = OSError(errno.EIO, "controlled advice failure")
        with patch.object(os, "posix_fadvise", side_effect=error):
            with self.assertRaises(OSError) as actual:
                sha(self.path)
        self.assertIs(error, actual.exception)

    def test_failed_hash_retains_the_primary_error_without_attempting_advice(self) -> None:
        import hashlib
        import os
        from unittest.mock import patch
        from extract_entity_geometry import sha
        error = OSError("controlled hash read failure")
        with patch.object(hashlib, "file_digest", side_effect=error), patch.object(os, "posix_fadvise", side_effect=OSError("secondary advice failure")) as advice:
            with self.assertRaises(OSError) as actual:
                sha(self.path)
            advice.assert_not_called()
        self.assertIs(error, actual.exception)

    def test_successful_class_verification_releases_both_owned_archive_readers(self) -> None:
        import os
        import zipfile
        from unittest.mock import patch
        import extract_entity_geometry as geometry
        control = GeometryArtifactStreamingTests("test_complete_record_preserves_every_returned_value")
        self.addCleanup(control.doCleanups)
        control.setUp()
        constructor = zipfile.ZipFile
        opened, advised = [], set()
        def open_archive(*args, **kwargs):
            archive = constructor(*args, **kwargs)
            opened.append(archive)
            return archive
        def advise(fd, offset, length, advice):
            self.assertEqual((0, 0, os.POSIX_FADV_DONTNEED), (offset, length, advice))
            for archive in opened:
                if archive.fp is not None and archive.fp.fileno() == fd:
                    advised.add(Path(archive.filename))
        with patch.object(geometry.zipfile, "ZipFile", side_effect=open_archive), patch.object(os, "posix_fadvise", side_effect=advise):
            self.assertEqual(control.raw, control.read()["raw"])
        self.assertEqual({control.client, control.preserved}, advised)
        self.assertTrue(all(archive.fp is None for archive in opened))

if __name__ == "__main__":
    unittest.main()
