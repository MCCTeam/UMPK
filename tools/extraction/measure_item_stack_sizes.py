"""Measure every item's default maximum stack size from matching native client and server jars of each flattened release."""

import argparse
import io
import json
from pathlib import Path
import re
import tempfile
from urllib.parse import unquote, urlsplit
import zipfile

from measure_block_interactions import unpack_jar
from measure_legacy_targeting import run_checked, sha256, unsigned_client, verify_artifact, write_json
from resolve_legacy_mining import methods, one, params, resolve

FIRST_FLATTENED_PROTOCOL = 393
HELPERS = ("PushDump", "MiningDump", "LegacyTagBinding", "LegacyMiningGeneric", "StackSizeDump")
LOG4J_SHIM_RELEASES = ("1.17", "1.17.1", "1.18", "1.18.1")


def tool_hashes() -> dict[str, str]:
    extraction = Path(__file__).resolve().parent
    sources = [*(extraction / "shape-extractor" / (name + ".java") for name in HELPERS), extraction / "resolve_legacy_mining.py", Path(__file__)]
    return {path.name: sha256(path) for path in sources}


def release_key(name: str) -> tuple[int, ...]:
    return tuple(int(part) for part in name.split("."))


def stack_size_bindings(item: str, item_source: str, stack_source: str) -> dict[str, str]:
    """Find the accessors through the only item property that defaults to 64."""
    property_field = one(re.findall(r"\bint\s+(\w+)\s*=\s*64\s*;", item_source), "stack size property")
    constructor = one([(params(match[1])[0], match[1].split()[-1], body) for match, body in methods(item_source, r"public\s+" + re.escape(item) + r"\(([^)]*)\)\s*\{")], "item constructor")
    field = one(re.findall(r"this\.(\w+)\s*=\s*" + re.escape(constructor[1]) + r"\." + re.escape(property_field) + r"\s*;", constructor[2]), "item stack size field")
    getter = one([match[1] for match, body in methods(item_source, r"public\s+final\s+int\s+(\w+)\(\)\s*\{") if re.fullmatch(r"\s*return\s+this\." + re.escape(field) + r"\s*;\s*", body)], "item stack size getter")
    stack = one([match[1] for match, body in methods(stack_source, r"public\s+int\s+(\w+)\(\)\s*\{") if re.fullmatch(r"\s*return\s+this\.\w+\(\)\." + re.escape(getter) + r"\(\)\s*;\s*", body)], "stack size getter")
    return {"item_max_stack_size": getter, "stack_max_stack_size": stack}


def resolve_symbols(official: Path, version: str) -> dict:
    symbols = resolve(official, version)
    tree = official / (version + "-decompiled")
    item, stack = (re.sub(r"/\*.*?\*/", "", (tree / (symbols[name] + ".java")).read_text(), flags=re.S) for name in ("item", "stack"))
    return {name: symbols[name] for name in ("version", "item", "stack", "bootstrap", "boot", "registries")} | stack_size_bindings(symbols["item"], item, stack) | {
        "sources": {symbols[name]: symbols["sources"][symbols[name]] for name in ("item", "stack", "bootstrap")}}


def select_releases(catalog: list[dict], requested: list[str] | None) -> list[dict]:
    flattened = [entry for entry in catalog if entry["protocol"] >= FIRST_FLATTENED_PROTOCOL]
    if requested is None:
        return flattened
    if set(requested) - {entry["name"] for entry in flattened}:
        raise ValueError("A requested release is absent from the flattened catalog")
    return [entry for entry in flattened if entry["name"] in requested]


def verify_origins(log: str, expected: Path) -> dict[str, str]:
    origins = {}
    for role, name, uri in re.findall(r"^native (\w+) class (\S+) from (\S+)$", log, re.M):
        if role in origins or urlsplit(uri).scheme != "file" or Path(unquote(urlsplit(uri).path)).resolve() != expected.resolve():
            raise ValueError(f"Native {role} class did not load from the measured artifact")
        origins[role] = name
    if set(origins) != {"item", "stack"}:
        raise ValueError("Missing native class origins")
    return origins


def verify_protocol(client: Path, entry: dict) -> None:
    """Releases before 1.14 carry no embedded version file, so their artifact hash is the only identity."""
    with zipfile.ZipFile(client) as archive:
        if "version.json" not in archive.namelist():
            if release_key(entry["name"]) >= (1, 14):
                raise ValueError("The client jar has no embedded version")
            return
        embedded = json.loads(archive.read("version.json"))
    # 1.14 through 1.14.2 append a build hash to the identifier.
    if (embedded["id"].split(" / ")[0], embedded["protocol_version"]) != (entry["name"], entry["protocol"]):
        raise ValueError("The embedded client version differs from the catalog")


def measure(entry: dict, official: Path, directory: Path, classes: Path, shim_source: Path, timeout: float) -> dict:
    version = entry["name"]
    downloads = official / "downloads" / version
    metadata = json.loads((downloads / "version.json").read_text())
    if metadata["id"] != version:
        raise ValueError("The download metadata names another release")
    jars = {side: downloads / (side + ".jar") for side in ("server", "client")}
    for side, artifact in jars.items():
        verify_artifact(artifact, metadata["downloads"][side]["sha1"])
    verify_protocol(jars["client"], entry)
    bindings, row = {}, {}
    if "server_mappings" in metadata["downloads"]:
        mapping_source = "mojang-proguard"
        for side in jars:
            bindings[side] = downloads / (side + "_mappings.txt")
            verify_artifact(bindings[side], metadata["downloads"][side + "_mappings"]["sha1"])
    elif release_key(version) >= (26, 1):
        mapping_source = "unobfuscated"
        bindings = dict.fromkeys(jars, "none")
    else:
        mapping_source = "obfuscated-source-derived"
        symbols = resolve_symbols(official, version)
        bindings = dict.fromkeys(jars, directory / "symbols.json")
        write_json(directory / "symbols.json", symbols)
        row["binding_sources_sha256"] = symbols["sources"]
    outputs = {}
    with tempfile.TemporaryDirectory(prefix="native-cp-", dir=directory) as temporary:
        cp = Path(temporary) / "server"
        cp.mkdir()
        with zipfile.ZipFile(jars["server"]) as bundled:
            nested = [name for name in bundled.namelist() if name.endswith(".jar") and name.startswith(("META-INF/versions/", "META-INF/libraries/"))]
            for name in nested:
                with zipfile.ZipFile(io.BytesIO(bundled.read(name))) as archive:
                    unpack_jar(archive, cp)
            if not nested:
                unpack_jar(bundled, cp)
        unsigned = Path(temporary) / "client-unsigned.jar"
        row["client_preservation"] = unsigned_client(jars["client"], unsigned)
        runtime = official / "runtimes" / ("java11" if release_key(version) < (1, 17) else "java25") / "bin"
        shim = []
        if version in LOG4J_SHIM_RELEASES:
            shim = [directory / "shim"]
            shim[0].mkdir()
            run_checked([str(official / "runtimes/java11/bin/javac"), "--release", "11", "-cp", str(cp), "-d", str(shim[0]), str(shim_source)], directory, directory / "shim-compile.log", timeout)
        for side, origin in (("server", cp), ("client", unsigned)):
            outputs[side] = directory / f"stack-sizes-{side}.json"
            log = directory / f"stack-sizes-{side}.log"
            paths = [*shim, classes, *([unsigned] if side == "client" else []), cp]
            run_checked([str(runtime / "java"), "-Xmx1G", "-XX:-UsePerfData", "-cp", ":".join(map(str, paths)), "StackSizeDump", str(bindings[side]), str(outputs[side])], directory, log, timeout)
            row[side + "_classes"] = verify_origins(log.read_text(), origin)
    if outputs["server"].read_bytes() != outputs["client"].read_bytes():
        raise ValueError("Native client and server stack sizes differ")
    sizes = json.loads(outputs["server"].read_text())["items"]
    return row | {"mapping_source": mapping_source, "client_sha256": sha256(jars["client"]), "server_sha256": sha256(jars["server"]),
                  "measurement_sha256": sha256(outputs["server"]), "items": len(sizes), "non_default": sum(size != 64 for size in sizes.values())}


def main() -> None:
    repo = Path(__file__).resolve().parents[2]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--official", type=Path, required=True)
    parser.add_argument("--measurements", type=Path, required=True, help="Fresh directory outside the source checkout")
    parser.add_argument("--data", type=Path, default=repo / "data/java")
    parser.add_argument("--versions", nargs="+")
    parser.add_argument("--timeout", type=float, default=180)
    args = parser.parse_args()
    official, destination = args.official.resolve(), args.measurements.resolve()
    if destination.is_relative_to(repo) or not 0 < args.timeout <= 300:
        raise ValueError("Use a fresh external measurement directory and a timeout in (0, 300] seconds")
    catalog = select_releases(json.loads((args.data / "versions.json").read_text())["versions"], args.versions)
    destination.mkdir(parents=True, exist_ok=False)
    classes = destination / "classes"
    classes.mkdir()
    extraction = repo / "tools/extraction"
    helpers = [extraction / "shape-extractor" / (name + ".java") for name in HELPERS]
    run_checked([str(official / "runtimes/java11/bin/javac"), "--release", "11", "-d", str(classes), *map(str, helpers)], destination, destination / "compile.log", args.timeout)
    write_json(destination / "measurement-tools.json", tool_hashes())
    reports = []
    for entry in catalog:
        directory = destination / entry["name"]
        directory.mkdir()
        row = {"version": entry["name"], "protocol": entry["protocol"], "status": "failed"}
        try:
            row |= measure(entry, official, directory, classes, extraction / "shape-extractor/log4j-shim/LogManager.java", args.timeout) | {"status": "complete"}
            print(f"{entry['name']}: {row['items']} items, {row['non_default']} not 64", flush=True)
        except Exception as error:
            row["error"] = str(error)
            print(f"{entry['name']}: FAILED: {error}", flush=True)
        reports.append(row)
        write_json(destination / "results.json", reports)
    if any(row["status"] != "complete" for row in reports):
        raise SystemExit(1)


if __name__ == "__main__":
    main()
