"""Run SCP:CB 1.3.11's new game, save and quit, and load paths on Windows."""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import shutil
import subprocess
import tempfile
import time
from pathlib import Path

from run_corpus import DEFAULT_CLI, REPO_ROOT

GAME_NAME = "BlitzCS-Soak"
GAME_SEED = "BlitzCS1311"
CATALOG = REPO_ROOT / "artifacts/windows-runtime-catalog/Win64.scpcb.json"


def replace_once(source: str, pattern: str, replacement: str) -> str:
    def substitute(match: re.Match[str]) -> str:
        return re.sub(r"\\g<([0-9]+)>", lambda ref: match[int(ref[1])], replacement)

    result, count = re.subn(pattern, substitute, source, flags=re.MULTILINE)
    if count != 1:
        raise ValueError(f"Expected exactly one SCP:CB 1.3.11 source match for {pattern!r}, got {count}")
    return result


def instrument(game: Path, cycles: int, dwell_ms: int) -> None:
    def edit(name: str, replacements: list[tuple[str, str]]) -> None:
        path = game / name
        # Latin-1 provides a lossless mapping for the original source bytes.
        source = path.read_bytes().decode("latin-1").replace("\r\n", "\n")
        for pattern, replacement in replacements:
            source = replace_once(source, pattern, replacement)
        path.write_bytes(source.encode("latin-1"))

    edit("Main.bb", [
        (r'^Local InitErrorStr\$ = ""[ \t]*$', r"\g<0>" + '\nSoakMark "startup"'),
        (r"^DrawLoading\(100, True\)[ \t]*$", r'\g<0>' + '\nSoakMark "initial-load-complete"'),
        (r"^MainMenuOpen = True[ \t]*$", r"\g<0>" + """
Global SoakPhase%, SoakCycles%, SoakNext%, SoakSavedTime%, SoakSavedCode%
Global SoakSavedRoom$, SoakSavePath$

Function SoakMark(line$)
    Local trace% = 0
    If FileType("blitzcs-soak.txt") = 1 Then
        trace = OpenFile("blitzcs-soak.txt")
        SeekFile trace, FileSize("blitzcs-soak.txt")
    Else
        trace = WriteFile("blitzcs-soak.txt")
    EndIf
    If trace = 0 Then RuntimeError "Could not open the soak event log"
    WriteLine trace, line
    CloseFile trace
End Function
"""),
        (r"^[ \t]+UpdateMainMenu\(\)[ \t]*$", rf"""
        If SoakPhase = 0 Then
            CurrSave = "{GAME_NAME}"
            RandomSeed = "{GAME_SEED}"
            IntroEnabled = False
            MainMenuTab = 1
            SoakPhase = 1
            SoakMark "menu"
        ElseIf SoakPhase = 3 Then
            LoadSaveGames()
            MainMenuTab = 2
            SoakPhase = 4
            SoakMark "menu"
        EndIf
\g<0>"""),
        (r"^[ \t]+UpdateStreamSounds\(\)[ \t]*$", rf"""
        If SoakPhase = 2 And Playable And CanSave And KillTimer >= 0 And MilliSecs() >= SoakNext Then
            MenuOpen = True
            QuitMSG = 1
        EndIf
\g<0>"""),
        (r'^([ \t]+)If (DrawButton\(.*"Save & Quit"\)) Then[ \t]*$', r"\g<1>If \g<2> Or SoakPhase = 2 Then"),
        (r'(^[ \t]+DropSpeed = 0[ \t]*\n[ \t]+SaveGame\(SavePath \+ CurrSave \+ "\\"\)[ \t]*$)', r"""
                        SoakSavedTime = PlayTime
                        SoakSavedCode = AccessCode
                        SoakSavedRoom = PlayerRoom\RoomTemplate\Name
                        SoakSavePath = SavePath + CurrSave + "\save.txt"
                        If FileType(SoakSavePath) = 1 Then DeleteFile SoakSavePath
\g<0>
                        If FileType(SoakSavePath) <> 1 Then RuntimeError "Soak save was not created"
                        If FileSize(SoakSavePath) <= 0 Then RuntimeError "Soak save is empty"
                        SoakMark "saved|" + FileSize(SoakSavePath)
                        SoakPhase = 3"""),
    ])
    edit("Menu.bb", [
        # Confirm the completed loading screen, including after a game is loaded.
        (r"^([ \t]+Until \(GetKey\(\)<>0 Or MouseHit\(1\)\))[ \t]*$", r"\g<1> Or percent = 100"),
        (r'^([ \t]+)If (DrawButton\(.*"START", False\)) Then[ \t]*$', r"\g<1>If \g<2> Or SoakPhase = 1 Then"),
        (r"^[ \t]+InitNewGame\(\)[ \t]*$", r"\g<0>" + rf"""
                    SoakMark "new"
                    SoakNext = MilliSecs() + {dwell_ms}
                    SoakPhase = 2"""),
        (r'^([ \t]+)If (DrawButton\(.*"Load", False\)) Then[ \t]*(?=\n[ \t]+LoadEntities\(\))',
         r'\g<1>If \g<2> Or (SoakPhase = 4 And SaveGames(i - 1) = "' + GAME_NAME + '") Then'),
        (r"^[ \t]+InitLoadGame\(\)[ \t]*$", r"\g<0>" + rf"""
                                        If PlayTime <> SoakSavedTime Or AccessCode <> SoakSavedCode Or RandomSeed <> "{GAME_SEED}" Then RuntimeError "Soak save values changed"
                                        If PlayerRoom\RoomTemplate\Name <> SoakSavedRoom Then RuntimeError "Soak save room changed"
                                        SoakCycles = SoakCycles + 1
                                        SoakMark "loaded|" + SoakCycles
                                        If SoakCycles >= {cycles} Then End
                                        SoakNext = MilliSecs() + {dwell_ms}
                                        SoakPhase = 2"""),
    ])


def prepare(source: Path, game: Path) -> None:
    shutil.copytree(source, game, ignore=shutil.ignore_patterns(".git", "Saves", "*.exe", "*.zip"))
    (game / "Saves").mkdir()
    options = game / "options.ini"
    content = options.read_bytes().decode("latin-1").replace("\r\n", "\n")
    for key, value in {
        "fullscreen": "false", "borderless windowed": "false", "gfx driver": "1",
        "launcher enabled": "false", "check for updates": "false", "play startup video": "false",
    }.items():
        content = replace_once(content, rf"^{key}\s*=[^\n]*$", f"{key} = {value}")
    options.write_bytes(content.encode("latin-1"))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--cli", type=Path, default=DEFAULT_CLI)
    parser.add_argument("--catalog", type=Path, default=CATALOG)
    parser.add_argument("--cycles", type=int, default=5)
    parser.add_argument("--dwell-seconds", type=int, default=120)
    parser.add_argument("--timeout", type=int, default=1200)
    args = parser.parse_args()
    if min(args.cycles, args.dwell_seconds, args.timeout) < 1:
        parser.error("Cycles, dwell time and timeout must be positive.")
    source = args.source.resolve()
    cli, catalog = args.cli.resolve(), args.catalog.resolve()
    for required in (source / "Main.bb", source / "Menu.bb", cli, catalog):
        if not required.is_file():
            parser.error(f"Missing input: {required}")

    temp = REPO_ROOT / "artifacts/tmp"
    temp.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="scpcb-soak-", dir=temp))
    print(f"SCP:CB soak working directory: {work}", flush=True)
    game = work / "game"
    prepare(source, game)
    instrument(game, args.cycles, args.dwell_seconds * 1000)
    app = game / "Soak.dll"
    report = {}
    try:
        with (work / "build.log").open("wb") as log:
            build = subprocess.run(
                ["dotnet", str(cli), "build", str(game / "Main.bb"), "--externals",
                 str(catalog), "--target", "windows-x64", "-o", str(app)],
                cwd=game, stdout=log, stderr=subprocess.STDOUT, timeout=180,
            )
        report["buildExitCode"] = build.returncode
        if build.returncode == 0 and app.is_file():
            start = time.monotonic()
            with (work / "run.log").open("wb") as log:
                try:
                    run = subprocess.run(["dotnet", str(app)], cwd=game, stdout=log,
                                         stderr=subprocess.STDOUT, timeout=args.timeout)
                    report["runExitCode"] = run.returncode
                finally:
                    report["durationSeconds"] = round(time.monotonic() - start, 2)
    except subprocess.TimeoutExpired as error:
        report["timeout"] = error.timeout
    trace = game / "blitzcs-soak.txt"
    events = trace.read_text(errors="replace").splitlines() if trace.is_file() else []
    save = game / "Saves" / GAME_NAME / "save.txt"
    report["events"] = events
    report["saveBytes"] = save.stat().st_size if save.is_file() else 0
    report["saveSha256"] = hashlib.sha256(save.read_bytes()).hexdigest() if save.is_file() else None
    report["gameErrorLogs"] = [item.name for item in game.glob("*error*.txt")]
    report["passed"] = (
        report.get("runExitCode") == 0 and completed_event_sequence(events, args.cycles)
        and report["saveBytes"] > 0 and not report["gameErrorLogs"]
        and report.get("durationSeconds", 0) >= args.cycles * args.dwell_seconds
    )
    output = json.dumps(report, indent=2) + "\n"
    (work / "report.json").write_text(output, encoding="utf-8")
    print(output, end="")
    return 0 if report["passed"] else 1


def completed_event_sequence(events: list[str], cycles: int) -> bool:
    prefix = ["startup", "initial-load-complete", "menu", "new"]
    if events[:len(prefix)] != prefix or len(events) != len(prefix) + 3 * cycles:
        return False
    for cycle in range(cycles):
        offset = len(prefix) + 3 * cycle
        saved, menu, loaded = events[offset:offset + 3]
        if not re.fullmatch(r"saved\|[1-9][0-9]*", saved) or menu != "menu" or loaded != f"loaded|{cycle + 1}":
            return False
    return True


if __name__ == "__main__":
    raise SystemExit(main())
