"""Compare deterministic BASIC state and frame fixtures against Blitz3D V1.118."""

from __future__ import annotations

import argparse
import json
import os
import shutil
import tempfile
from pathlib import Path

from run_corpus import (
    DEFAULT_CATALOG, DEFAULT_CLI, REPO_ROOT, _run_and_capture, compare_bmps, compile_blitzcs,
    compile_original, runtime_failed,
)

FIXTURES = Path(__file__).with_name("fixtures")
EXPECTED = {
    "core": [
        "arguments=alpha beta", "size=8", "tail=0", "copy=12345678", "written=4", "read=4",
        "file-type=1", "file-size=4", "readback=12345678", "seed=48271", "last=pha",
    ],
    "graphics": [
        "startup", "save=1", "load=1", "pixel=2113664", "terrain-size=4", "terrain-height=498",
        "terrain-x=11000", "terrain-y=20498", "terrain-z=31000",
    ],
}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fixture", choices=EXPECTED)
    parser.add_argument("--cli", type=Path, default=DEFAULT_CLI)
    parser.add_argument("--catalog", type=Path, default=DEFAULT_CATALOG)
    parser.add_argument("--report", type=Path)
    args = parser.parse_args()
    home = os.environ.get("BLITZ3D_HOME")
    if not home or not (Path(home) / "bin/blitzcc.exe").is_file():
        print("SKIP: set BLITZ3D_HOME to an extracted Blitz3D V1.118 SDK.")
        return 2

    work_root = REPO_ROOT / "artifacts/tmp"
    work_root.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix=f"{args.fixture}-state-", dir=work_root))
    sdk = work / "sdk"
    for component in ("bin", "cfg", "userlibs"):
        shutil.copytree(Path(home) / component, sdk / component)
    (sdk / "tmp").mkdir()
    env = {**os.environ, "blitzpath": str(sdk)}
    expected = EXPECTED[args.fixture]
    fixture = FIXTURES / f"{args.fixture}-state.bb"
    extra_args = ["alpha", "beta"] if args.fixture == "core" else []
    report = {"workDir": str(work), "expected": expected}
    runs = {}
    for engine in ("original", "blitzcs"):
        directory = work / engine
        directory.mkdir()
        source = directory / fixture.name
        shutil.copyfile(fixture, source)
        item = {"path": str(source), "rel": fixture.name}
        if engine == "original":
            build = compile_original(sdk, item, directory, 30)
            command = [build["exe"]]
        else:
            build = compile_blitzcs(item, args.cli.resolve(), args.catalog.resolve(), directory, 30)
            command = ["dotnet", build["dll"]]
        run = {"build": build}
        runs[engine] = run
        if build["ok"]:
            run["process"] = _run_and_capture(command + extra_args, directory, env, 15, directory / "window.bmp")
        state = directory / "state.txt"
        run["state"] = state.read_text(encoding="ascii").splitlines() if state.is_file() else []

    report["runs"] = runs
    report["passed"] = all(
        "process" in run and run["process"]["exitCode"] == 0 and not runtime_failed(run["process"])
        and run["state"] == expected for run in runs.values()
    )
    if args.fixture == "graphics":
        report["imageDiff"] = compare_bmps(work / "original/frame.bmp", work / "blitzcs/frame.bmp")
        report["passed"] &= report["imageDiff"].get("withinTolerance", False)
    report_path = args.report or REPO_ROOT / f"artifacts/compat_corpus/{args.fixture}-state.json"
    report_path.parent.mkdir(parents=True, exist_ok=True)
    result = json.dumps(report, indent=2) + "\n"
    report_path.write_text(result, encoding="utf-8")
    print(result, end="")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
