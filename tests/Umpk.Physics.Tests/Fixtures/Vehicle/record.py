#!/usr/bin/env python3
"""Records the vehicle scenarios on the official client classes of each given version. See README.md."""

import argparse
import gzip
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import zipfile

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[3]
EXTRACTION = REPO / "tools/extraction"
sys.path.insert(0, str(EXTRACTION))

from measure_block_interactions import unpack_jar  # noqa: E402
from measure_legacy_targeting import run_checked, unsigned_client, verify_artifact  # noqa: E402


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--official", type=Path, required=True)
    parser.add_argument("--work", type=Path, required=True, help="a new directory outside the repository")
    parser.add_argument("--script", type=Path, required=True)
    parser.add_argument("--versions", nargs="+", required=True)
    args = parser.parse_args()
    official, work = args.official.resolve(), args.work.resolve()
    if work.is_relative_to(REPO):
        raise ValueError("the work directory must lie outside the repository")
    classes = work / "classes"
    classes.mkdir(parents=True)
    tools = EXTRACTION / "shape-extractor"
    sources = [tools / f"{name}.java" for name in ("PushDump", "MiningDump", "EntityPlacementProbe", "EntityPlacementGeometry", "EntityWorldSource")]
    sources += [HERE / "VehicleWorldSource.java", HERE / "VehicleRecorder.java"]
    run_checked([str(official / "runtimes/java11/bin/javac"), "-J-Xmx512M", "-nowarn", "--release", "11", "-d", str(classes), *map(str, sources)], work, work / "compile.log", 120)
    failed = []
    for version in args.versions:
        directory = work / version
        directory.mkdir()
        try:
            record(official, version, directory, classes, args.script.resolve(), work / f"{version}.{args.script.stem}.tsv.gz")
            print(version, "recorded", flush=True)
        except (OSError, ValueError, RuntimeError, subprocess.SubprocessError) as error:
            failed.append(version)
            print(version, "failed:", str(error)[-1500:], flush=True)
    sys.exit(1 if failed else 0)


def record(official: Path, version: str, directory: Path, classes: Path, script: Path, output: Path) -> None:
    downloads = official / "downloads" / version
    metadata = json.loads((downloads / "version.json").read_text())
    for side, name in (("server", "server.jar"), ("client", "client.jar"), ("client_mappings", "client_mappings.txt")):
        if side in metadata["downloads"]:
            verify_artifact(downloads / name, metadata["downloads"][side]["sha1"])
    with tempfile.TemporaryDirectory(prefix="native-", dir=directory) as temporary:
        root = Path(temporary)
        with zipfile.ZipFile(downloads / "server.jar") as bundle:
            inner = [name for name in bundle.namelist() if name.endswith(".jar") and name.startswith(("META-INF/versions/", "META-INF/libraries/"))]
            for name in inner:
                with zipfile.ZipFile(io.BytesIO(bundle.read(name))) as archive:
                    unpack_jar(archive, root)
            if not inner:
                unpack_jar(bundle, root)
        client = root / "client-unsigned.jar"
        unsigned_client(downloads / "client.jar", client)
        parts = [str(classes), str(client), str(root)]
        if version in ("1.17", "1.17.1", "1.18", "1.18.1"):
            shim = directory / "shim"
            shim.mkdir()
            run_checked([str(official / "runtimes/java25/bin/javac"), "-J-Xmx512M", "--release", "11", "-cp", str(root), "-d", str(shim), str(EXTRACTION / "shape-extractor/log4j-shim/LogManager.java")], directory, directory / "shim.log", 120)
            parts.insert(0, str(shim))
        old = tuple(int(part) for part in version.split(".")) < (1, 17)
        java = str(official / "runtimes" / ("java11" if old else "java25") / "bin/java")
        mapping = downloads / "client_mappings.txt"
        names = str(mapping) if mapping.exists() else "none"
        adapter = directory / "adapter"
        adapter.mkdir()
        run_checked([java, "-Xmx1G", "-cp", os.pathsep.join(parts), "VehicleWorldSource", names, str(adapter)], directory, directory / "adapter.log", 180)
        run_checked([str(official / "runtimes/java25/bin/javac"), "-J-Xmx512M", "-nowarn", "--release", "11", "-cp", os.pathsep.join(parts), "-d", str(adapter), str(adapter / "EntityWorldAdapter.java"), str(adapter / "EntityPlayerAdapter.java")], directory, directory / "adapter-compile.log", 180)
        plain = directory / "recording.tsv"
        run_checked([java, "-Xmx1G", "-cp", os.pathsep.join([str(adapter), *parts]), "VehicleRecorder", names, str(root), str(select(script, version, directory / "script.txt")), str(plain)], directory, directory / "record.log", 300)
        output.write_bytes(gzip.compress(plain.read_bytes(), mtime=0))


def select(script: Path, version: str, output: Path) -> Path:
    """Leaves out the scenarios that name this version in a "not" line."""
    parts = script.read_text().split("\nscenario ")
    kept = [part for part in parts if not any(line.startswith("not ") and version in line.split()[1:] for line in part.splitlines())]
    text = "\nscenario ".join(kept)
    output.write_text("\n".join(line for line in text.splitlines() if not line.startswith("not ")) + "\n")
    return output


if __name__ == "__main__":
    main()
