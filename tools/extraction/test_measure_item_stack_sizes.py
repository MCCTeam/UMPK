import json
from pathlib import Path
import tempfile
import unittest
import zipfile

from measure_item_stack_sizes import release_key, select_releases, stack_size_bindings, verify_origins, verify_protocol

ITEM = """
public class asw {
   private final int m;
   private final int n;
   public asw(asw.a var1) {
      this.m = var1.a;
      this.n = var1.b;
   }
   public final int i() {
      return this.m;
   }
   public final int j() {
      return this.n;
   }
   public static class a {
      private int a = 64;
      private int b;
   }
}
"""
STACK = """
public final class ata {
   public int c() {
      return this.b().i();
   }
   public int h() {
      return this.b().j();
   }
}
"""


class ItemStackSizeMeasurementTests(unittest.TestCase):
    def test_bindings_follow_the_property_that_defaults_to_64(self):
        self.assertEqual({"item_max_stack_size": "i", "stack_max_stack_size": "c"}, stack_size_bindings("asw", ITEM, STACK))

    def test_ambiguous_or_missing_bindings_are_rejected(self):
        for item, stack in ((ITEM.replace("int b;", "int b = 64;"), STACK), (ITEM.replace("= 64", "= 1"), STACK),
                            (ITEM, STACK.replace(".j()", ".i()")), (ITEM, STACK.replace(".i()", ".k()"))):
            with self.subTest(item=item, stack=stack), self.assertRaises(ValueError):
                stack_size_bindings("asw", item, stack)

    def test_selects_every_flattened_release_or_the_requested_ones(self):
        catalog = [{"name": "1.12.2", "protocol": 340}, {"name": "1.13", "protocol": 393}, {"name": "26.4.1", "protocol": 779}]
        self.assertEqual(["1.13", "26.4.1"], [entry["name"] for entry in select_releases(catalog, None)])
        self.assertEqual(["1.13"], [entry["name"] for entry in select_releases(catalog, ["1.13"])])
        with self.assertRaises(ValueError):
            select_releases(catalog, ["1.12.2"])

    def test_class_origins_must_be_the_measured_artifact(self):
        log = "native item class a from file:/work/client.jar\nnative stack class b from file:/work/client.jar\n"
        self.assertEqual({"item": "a", "stack": "b"}, verify_origins(log, Path("/work/client.jar")))
        for broken in (log.replace("client", "other"), log.splitlines()[0], ""):
            with self.subTest(log=broken), self.assertRaises(ValueError):
                verify_origins(broken, Path("/work/client.jar"))

    def test_embedded_version_must_match_the_catalog(self):
        with tempfile.TemporaryDirectory() as temporary:
            jar = Path(temporary) / "client.jar"
            with zipfile.ZipFile(jar, "w") as archive:
                archive.writestr("version.json", json.dumps({"id": "26.4", "protocol_version": 778}))
            verify_protocol(jar, {"name": "26.4", "protocol": 778})
            with self.assertRaises(ValueError):
                verify_protocol(jar, {"name": "26.4", "protocol": 779})
            with zipfile.ZipFile(jar, "w") as archive:
                archive.writestr("version.json", json.dumps({"id": "1.14.2 / f647ba8d", "protocol_version": 485}))
            verify_protocol(jar, {"name": "1.14.2", "protocol": 485})
            with zipfile.ZipFile(jar, "w") as archive:
                archive.writestr("a.class", b"")
            verify_protocol(jar, {"name": "1.13.2", "protocol": 404})
            with self.assertRaises(ValueError):
                verify_protocol(jar, {"name": "1.14", "protocol": 477})

    def test_release_order_is_numeric(self):
        self.assertLess(release_key("1.16.5"), release_key("1.17"))
        self.assertLess(release_key("1.21.9"), release_key("1.21.10"))


if __name__ == "__main__":
    unittest.main()
