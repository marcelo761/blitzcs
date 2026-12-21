#!/usr/bin/env python3
"""Differential parity runner comparing BlitzCS runtime directly against native Blitz3D V1.118.

Invokes %BLITZ3D_HOME%\\bin\\blitzcc.exe directly (does not use or modify tools/original_blitz3d_adapter.py).
Exits cleanly with status 0 and a SKIPPED notice when BLITZ3D_HOME is not set.
"""

from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wintypes
import json
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import time
from dataclasses import dataclass, asdict
from pathlib import Path
from typing import Callable


REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_BLITZ_HOME = os.environ.get("BLITZ3D_HOME", "")


@dataclass
class CaseResult:
    name: str
    status: str  # pass | fail | deliberate_diff | skipped | error
    original_exit: int | None
    blitzcs_exit: int | None
    diffs: list[str]
    note: str = ""
    original_output: str = ""
    blitzcs_output: str = ""


def read_text_lossless(path: Path) -> str:
    return path.read_bytes().decode("cp1252", errors="replace").replace("\r\n", "\n")


def find_dialog_text_and_close(pid: int, timeout_s: float) -> tuple[bool, str, bool]:
    """Wait for a process; if it pops a Win32 dialog owned by `pid`, record its text and send WM_CLOSE."""
    if sys.platform != "win32":
        return False, "", False

    user32 = ctypes.windll.user32
    found_text: list[str] = []
    closed_any = False

    WNDENUMPROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

    def get_text(hwnd: int) -> str:
        length = user32.GetWindowTextLengthW(hwnd)
        if length <= 0:
            return ""
        buf = ctypes.create_unicode_buffer(length + 1)
        user32.GetWindowTextW(hwnd, buf, length + 1)
        return buf.value

    def enum_children(parent: int, collected: list[str]) -> None:
        def cb(hwnd: int, _lp: int) -> bool:
            cls = ctypes.create_unicode_buffer(64)
            user32.GetClassNameW(hwnd, cls, 64)
            if cls.value.lower() == "static":
                txt = get_text(hwnd).strip()
                if txt:
                    collected.append(txt)
            return True

        user32.EnumChildWindows(parent, WNDENUMPROC(cb), 0)

    def enum_top(hwnd: int, _lp: int) -> bool:
        nonlocal closed_any
        win_pid = wintypes.DWORD(0)
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(win_pid))
        if win_pid.value != pid:
            return True
        if not user32.IsWindowVisible(hwnd):
            return True
        cls = ctypes.create_unicode_buffer(64)
        user32.GetClassNameW(hwnd, cls, 64)
        if cls.value == "#32770":
            title = get_text(hwnd)
            parts: list[str] = []
            enum_children(hwnd, parts)
            if parts or title:
                found_text.append(f"[{title}] " + " | ".join(parts))
            # Dismiss our own child probe dialog with WM_CLOSE (IDOK/IDCANCEL).
            user32.PostMessageW(hwnd, 0x0010, 0, 0)
            closed_any = True
        return True

    deadline = time.monotonic() + timeout_s
    while time.monotonic() < deadline:
        user32.EnumWindows(WNDENUMPROC(enum_top), 0)
        if closed_any:
            time.sleep(0.1)
            break
        time.sleep(0.05)
    return closed_any, " ; ".join(found_text), time.monotonic() >= deadline


def run_original_blitz3d(
    blitz_home: Path,
    source: str,
    workdir: Path,
    name: str,
    debug: bool = False,
    timeout_s: float = 10.0,
) -> tuple[int | None, str, str, str]:
    """Compile and run `source` using native blitzcc.exe. Returns (exit_code, file_out, dialog_text, err)."""
    bb_path = workdir / f"{name}.bb"
    exe_path = workdir / f"{name}.exe"
    out_path = workdir / f"{name}.out"
    bb_path.write_bytes(source.replace("\n", "\r\n").encode("cp1252"))

    env = os.environ.copy()
    env["blitzpath"] = str(blitz_home)
    env["BLITZ3D_HOME"] = str(blitz_home)
    cmd = [str(blitz_home / "bin" / "blitzcc.exe"), "+q"]
    if debug:
        cmd.append("-d")
    cmd.extend(["-o", str(exe_path), str(bb_path)])

    comp = subprocess.run(cmd, cwd=workdir, env=env, capture_output=True, text=True, timeout=30)
    if comp.returncode != 0 or not exe_path.exists():
        return comp.returncode, "", "", f"blitzcc failed ({comp.returncode}): {comp.stdout} {comp.stderr}"

    proc = subprocess.Popen(
        [str(exe_path)],
        cwd=workdir,
        env=env,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
    )
    dialog_holder: list[tuple[bool, str, bool]] = []
    stop_event = threading.Event()

    def watch() -> None:
        while not stop_event.is_set() and proc.poll() is None:
            closed, text, _ = find_dialog_text_and_close(proc.pid, 0.25)
            if closed:
                dialog_holder.append((closed, text, False))
                return

    watcher = threading.Thread(target=watch, daemon=True)
    watcher.start()
    try:
        stdout_b, stderr_b = proc.communicate(timeout=timeout_s)
        exit_code = proc.returncode
    except subprocess.TimeoutExpired:
        proc.kill()
        stdout_b, stderr_b = proc.communicate()
        exit_code = None
    finally:
        stop_event.set()
        watcher.join(timeout=1.0)

    file_out = read_text_lossless(out_path) if out_path.exists() else ""
    dialog_text = " ; ".join(t for _, t, _ in dialog_holder if t)
    err = (stderr_b or b"").decode("cp1252", errors="replace").strip()
    return exit_code, file_out, dialog_text, err


def build_blitzcs_catalog(catalog_path: Path) -> None:
    """Create a minimal external catalog binding only Blitz3DCS.Runtime and BlitzCS.LegacyRuntime."""
    rt_dir = REPO_ROOT / "src" / "Blitz3DCS.Runtime" / "bin" / "Release" / "net10.0"
    leg_dir = REPO_ROOT / "src" / "BlitzCS.LegacyRuntime" / "bin" / "Release" / "net10.0"
    rt_dll = rt_dir / "Blitz3DCS.Runtime.dll"
    leg_dll = leg_dir / "BlitzCS.LegacyRuntime.dll"
    if not rt_dll.exists() or not leg_dll.exists():
        raise FileNotFoundError("Build BlitzCS.slnx in Release before running runtime parity.")

    helper_proj = Path(tempfile.gettempdir()) / "blitzcs_rt_cat_gen"
    helper_proj.mkdir(parents=True, exist_ok=True)
    # Build via inline Python inspection? Better: invoke GenerateWindowsRuntimeCatalog if SDL3 exists,
    # otherwise use a tiny reflection script via `dotnet fsi` or a tiny csproj.
    csproj = helper_proj / "gen.csproj"
    csproj.write_text(
        f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="{(REPO_ROOT / 'src' / 'Blitz3DCS.Runtime' / 'Blitz3DCS.Runtime.csproj').as_posix()}" />
    <ProjectReference Include="{(REPO_ROOT / 'src' / 'BlitzCS.LegacyRuntime' / 'BlitzCS.LegacyRuntime.csproj').as_posix()}" />
  </ItemGroup>
</Project>
""",
        encoding="utf-8",
    )
    prog = helper_proj / "Program.cs"
    prog.write_text(
        """using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Blitz3DCS.Runtime;
using BlitzCS.LegacyRuntime;

var outPath = args[0];
var functions = new SortedDictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
var types = new[] {
    typeof(LegacyStrings), typeof(LegacySystem), typeof(LegacyMath),
    typeof(LegacyTimers), typeof(LegacyFiles), typeof(LegacyStreams),
    typeof(LegacyBanks), typeof(LegacyErrors)
};
foreach (var type in types)
{
    foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
    {
        if (method.IsSpecialName) continue;
        if (method.IsGenericMethodDefinition) continue;
        if (type == typeof(LegacyBanks) && method.Name is "WithPointer" or "WithBytes" or "CloseBanks") continue;
        if (type == typeof(LegacyFiles) && method.Name == "AssetPath") continue;
        var parameters = method.GetParameters();
        if (parameters.Any(p => p.ParameterType != typeof(int) && p.ParameterType != typeof(float) && p.ParameterType != typeof(string))) continue;
        if (method.ReturnType != typeof(void) && method.ReturnType != typeof(int) && method.ReturnType != typeof(float) && method.ReturnType != typeof(string)) continue;
        var names = new JsonArray();
        foreach (var p in parameters) names.Add(ScalarType(p.ParameterType));
        var obj = new JsonObject
        {
            ["name"] = method.Name,
            ["assembly"] = Path.GetFullPath(type.Assembly.Location),
            ["type"] = type.FullName,
            ["method"] = method.Name,
            ["parameters"] = names,
            ["returnType"] = ScalarType(method.ReturnType)
        };
        var defaults = parameters.SkipWhile(p => !p.HasDefaultValue).ToArray();
        if (defaults.Length > 0)
            obj["defaults"] = JsonSerializer.SerializeToNode(defaults.Select(p => p.DefaultValue).ToArray());
        functions[method.Name] = obj;
    }
}
// Match Blitz3D Void return types for commands returning Int32 status where profile specifies Void.
var root = new JsonObject { ["functions"] = new JsonArray(functions.Values.Cast<JsonNode>().ToArray()) };
File.WriteAllText(outPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\\n");
static string ScalarType(Type t) => t == typeof(void) ? "Void" : t == typeof(int) ? "Integer" : t == typeof(float) ? "Float" : "String";
""",
        encoding="utf-8",
    )
    res = subprocess.run(
        ["dotnet", "run", "--project", str(csproj), "-c", "Release", "--", str(catalog_path)],
        capture_output=True,
        text=True,
        timeout=120,
    )
    if res.returncode != 0:
        raise RuntimeError(f"Catalog generation failed: {res.stdout}\n{res.stderr}")


def run_blitzcs(
    catalog_path: Path,
    source: str,
    workdir: Path,
    name: str,
    timeout_s: float = 15.0,
) -> tuple[int | None, str, str]:
    bb_path = workdir / f"{name}.bb"
    out_path = workdir / f"{name}.out"
    bb_path.write_bytes(source.replace("\n", "\r\n").encode("cp1252"))
    cli_dll = REPO_ROOT / "src" / "BlitzCS.CLI" / "bin" / "Release" / "net10.0" / "BlitzCS.CLI.dll"
    try:
        res = subprocess.run(
            ["dotnet", str(cli_dll), "run", str(bb_path), "--externals", str(catalog_path)],
            cwd=workdir,
            capture_output=True,
            timeout=timeout_s,
        )
        exit_code = res.returncode
        stderr = (res.stderr or b"").decode("utf-8", errors="replace").strip()
    except subprocess.TimeoutExpired:
        exit_code = None
        stderr = "TIMEOUT"
    file_out = read_text_lossless(out_path) if out_path.exists() else ""
    return exit_code, file_out, stderr


def compare_lines(orig: str, cs: str) -> list[str]:
    ol = orig.splitlines()
    cl = cs.splitlines()
    diffs: list[str] = []
    n = max(len(ol), len(cl))
    for i in range(n):
        a = ol[i] if i < len(ol) else "<EOF>"
        b = cl[i] if i < len(cl) else "<EOF>"
        if a != b:
            diffs.append(f"line {i + 1}: orig={a!r} != blitzcs={b!r}")
    return diffs


def banks_probe_bb(out_name: str) -> str:
    return f"""
Global out = WriteFile("{out_name}")
Function Emit(s$)
    WriteLine out, s
End Function

; Default & zero size
b0 = CreateBank()
Emit "def_size=" + BankSize(b0)
FreeBank b0

bz = CreateBank(0)
Emit "zero_size=" + BankSize(bz)
FreeBank bz

; All widths, signed/unsigned, narrowing, endianness, unaligned
b = CreateBank(32)
Emit "init_byte=" + PeekByte(b, 0)
Emit "init_int=" + PeekInt(b, 4)
PokeByte b, 0, 0
Emit "pb_0=" + PeekByte(b, 0)
PokeByte b, 0, 127
Emit "pb_127=" + PeekByte(b, 0)
PokeByte b, 0, 128
Emit "pb_128=" + PeekByte(b, 0)
PokeByte b, 0, 255
Emit "pb_255=" + PeekByte(b, 0)
PokeByte b, 0, 256
Emit "pb_256=" + PeekByte(b, 0)
PokeByte b, 0, -1
Emit "pb_m1=" + PeekByte(b, 0)
PokeByte b, 0, -256
Emit "pb_m256=" + PeekByte(b, 0)

PokeShort b, 2, 0
Emit "ps_0=" + PeekShort(b, 2)
PokeShort b, 2, 32767
Emit "ps_32767=" + PeekShort(b, 2)
PokeShort b, 2, 32768
Emit "ps_32768=" + PeekShort(b, 2)
PokeShort b, 2, 65535
Emit "ps_65535=" + PeekShort(b, 2)
PokeShort b, 2, 65536
Emit "ps_65536=" + PeekShort(b, 2)
PokeShort b, 2, -1
Emit "ps_m1=" + PeekShort(b, 2)

PokeInt b, 4, $01020304
Emit "le0=" + PeekByte(b, 4) + "," + PeekByte(b, 5) + "," + PeekByte(b, 6) + "," + PeekByte(b, 7)
Emit "ps_lo=" + PeekShort(b, 4) + ",hi=" + PeekShort(b, 6)
Emit "unaligned_i=" + PeekInt(b, 5)
PokeInt b, 4, -1
Emit "pi_m1=" + PeekInt(b, 4)
PokeInt b, 4, $7FFFFFFF
Emit "pi_max=" + PeekInt(b, 4)
PokeInt b, 4, $80000000
Emit "pi_min=" + PeekInt(b, 4)

PokeFloat b, 12, 1.5
Emit "pf_1.5=" + PeekFloat(b, 12) + ",bits=" + Hex(PeekInt(b, 12))
PokeFloat b, 12, -3.25
Emit "pf_m3.25=" + PeekFloat(b, 12) + ",bits=" + Hex(PeekInt(b, 12))
PokeFloat b, 17, 2.5
Emit "pf_unaligned=" + PeekFloat(b, 17)

; Resize shrink and grow (only inspect preserved prefix)
PokeInt b, 0, $11223344
PokeInt b, 4, $55667788
ResizeBank b, 4
Emit "resize_shrink=" + BankSize(b) + "," + Hex(PeekInt(b, 0))
ResizeBank b, 16
Emit "resize_grow=" + BankSize(b) + "," + Hex(PeekInt(b, 0))
ResizeBank b, 16
Emit "resize_same=" + BankSize(b)

; Overlap copy forward and backward
For i = 0 To 9
    PokeByte b, i, i + 65
Next
CopyBank b, 0, b, 2, 6
s$ = ""
For i = 0 To 9
    s = s + Chr(PeekByte(b, i))
Next
Emit "copy_fwd=" + s

For i = 0 To 9
    PokeByte b, i, i + 65
Next
CopyBank b, 2, b, 0, 6
s = ""
For i = 0 To 9
    s = s + Chr(PeekByte(b, i))
Next
Emit "copy_bwd=" + s

; Zero-count copy
CopyBank b, 0, b, 0, 0
Emit "copy_zero=ok"

; Cross-bank copy
b2 = CreateBank(8)
CopyBank b, 0, b2, 0, 8
s = ""
For i = 0 To 7
    s = s + Chr(PeekByte(b2, i))
Next
Emit "copy_cross=" + s

FreeBank b2
FreeBank b

CloseFile out
End
"""


def files_probe_bb(out_name: str, scratch_prefix: str) -> str:
    return f"""
Global out = WriteFile("{out_name}")
Function Emit(s$)
    WriteLine out, s
End Function

fdir$ = "{scratch_prefix}_dir"
CreateDir fdir
Emit "dir_type=" + FileType(fdir)
Emit "dir_type_slash=" + FileType(fdir + "\\")
Emit "dir_size=" + FileSize(fdir)
Emit "missing_type=" + FileType("{scratch_prefix}_nope.dat")
Emit "missing_size=" + FileSize("{scratch_prefix}_nope.dat")

; Binary primitives + strings
bin$ = fdir + "\\bin.dat"
wf = WriteFile(bin)
Emit "wf_eof=" + Eof(wf)
WriteByte wf, 0
WriteByte wf, 128
WriteByte wf, 255
WriteByte wf, -1
WriteShort wf, 0
WriteShort wf, 32768
WriteShort wf, 65535
WriteShort wf, -1
WriteInt wf, 0
WriteInt wf, -1
WriteInt wf, $7FFFFFFF
WriteInt wf, $80000000
WriteFloat wf, 1.5
WriteFloat wf, -3.25
WriteString wf, ""
WriteString wf, "hello"
WriteString wf, "a" + Chr(0) + "b"
WriteString wf, String("Z", 1024)
Emit "wf_pos=" + FilePos(wf)
CloseFile wf

Emit "bin_type=" + FileType(bin)
Emit "bin_type_slash=" + FileType(bin + "\\")
Emit "bin_size=" + FileSize(bin)

rf = ReadFile(bin)
Emit "rf_eof0=" + Eof(rf)
Emit "rf_avail0=" + ReadAvail(rf)
Emit "rb=" + ReadByte(rf) + "," + ReadByte(rf) + "," + ReadByte(rf) + "," + ReadByte(rf)
Emit "rs=" + ReadShort(rf) + "," + ReadShort(rf) + "," + ReadShort(rf) + "," + ReadShort(rf)
Emit "ri=" + ReadInt(rf) + "," + ReadInt(rf) + "," + Hex(ReadInt(rf)) + "," + Hex(ReadInt(rf))
Emit "rf=" + ReadFloat(rf) + "," + ReadFloat(rf)
Emit "rstr0=" + Len(ReadString(rf))
Emit "rstr1=" + ReadString(rf)
s_nul$ = ReadString(rf)
Emit "rstr_nul_len=" + Len(s_nul) + ",c0=" + Asc(Mid(s_nul,1,1)) + ",c1=" + Asc(Mid(s_nul,2,1)) + ",c2=" + Asc(Mid(s_nul,3,1))
s_big$ = ReadString(rf)
Emit "rstr_big_len=" + Len(s_big) + ",first=" + Left(s_big,1) + ",last=" + Right(s_big,1)
Emit "rf_eof_end=" + Eof(rf)
Emit "rf_avail_end=" + ReadAvail(rf)
Emit "rf_pos_end=" + FilePos(rf)
Emit "seek0=" + SeekFile(rf, 0) + ",pos=" + FilePos(rf) + ",b0=" + ReadByte(rf)
Emit "seek4=" + SeekFile(rf, 4) + ",pos=" + FilePos(rf)
Emit "seek_neg=" + SeekFile(rf, -5) + ",pos=" + FilePos(rf)
Emit "seek_past=" + SeekFile(rf, FileSize(bin) + 10) + ",eof=" + Eof(rf) + ",rb_eof=" + ReadByte(rf)
CloseFile rf

; Text lines: CRLF, LF, empty, no trailing newline
txt$ = fdir + "\\lines.txt"
wt = WriteFile(txt)
WriteLine wt, "alpha"
WriteLine wt, ""
WriteLine wt, "beta"
WriteByte wt, 103 ; 'g'
WriteByte wt, 97  ; 'a'
WriteByte wt, 10  ; LF only
WriteByte wt, 110 ; 'n'
WriteByte wt, 111 ; 'o'
CloseFile wt

rt = ReadFile(txt)
While Not Eof(rt)
    Emit "line=" + ReadLine(rt)
Wend
CloseFile rt

; CopyFile & DeleteFile
cp$ = fdir + "\\copy.txt"
CopyFile txt, cp
Emit "cp_size=" + FileSize(cp) + ",eq=" + (FileSize(cp) = FileSize(txt))
CopyFile fdir + "\\missing.txt", fdir + "\\should_not_exist.txt"
Emit "cp_missing=" + FileType(fdir + "\\should_not_exist.txt")
CopyFile cp, cp
Emit "cp_self=" + FileSize(cp)

; ReadDir / NextFile / CloseDir
d = ReadDir(fdir)
has_dot = 0
has_dotdot = 0
count = 0
Repeat
    nm$ = NextFile(d)
    If nm = "" Then Exit
    If nm = "." Then has_dot = 1
    If nm = ".." Then has_dotdot = 1
    count = count + 1
Forever
CloseDir d
Emit "readdir_dot=" + has_dot + ",dotdot=" + has_dotdot + ",count=" + count
Emit "readdir_missing=" + ReadDir(fdir + "\\missing_sub")

; WriteBytes (within bounds so ReadBytes sees identical file contents)
bk = CreateBank(16)
For i = 0 To 15
    PokeByte bk, i, 65 + i
Next
bfile$ = fdir + "\\bytes.dat"
wf2 = WriteFile(bfile)
Emit "wb1=" + WriteBytes(bk, wf2, 2, 5)
Emit "wb2=" + WriteBytes(bk, wf2, 12, 4)
CloseFile wf2
Emit "bfile_size=" + FileSize(bfile)
bk2 = CreateBank(10)
rf2 = ReadFile(bfile)
Emit "rb1=" + ReadBytes(bk2, rf2, 1, 4)
Emit "rb_val=" + PeekByte(bk2, 1) + "," + PeekByte(bk2, 4)
Emit "rb_rest=" + ReadBytes(bk2, rf2, 0, 10)
Emit "rb_eof=" + ReadBytes(bk2, rf2, 0, 10)
CloseFile rf2
FreeBank bk
FreeBank bk2

; CopyStream
cspath$ = fdir + "\\copied_stream.dat"
sr = ReadFile(bfile)
sw = WriteFile(cspath)
CopyStream sr, sw, 3
CloseFile sr
CloseFile sw
Emit "cs_size=" + FileSize(cspath)

; Cleanup + DeleteDir (non-empty should fail)
DeleteDir fdir
Emit "del_nonempty=" + FileType(fdir)
DeleteFile bin
DeleteFile txt
DeleteFile cp
DeleteFile bfile
DeleteFile cspath
Emit "del_file=" + FileType(bin)
DeleteDir fdir
Emit "del_empty=" + FileType(fdir)

; OpenFile read-write
rw$ = "{scratch_prefix}_rw.dat"
wf3 = WriteFile(rw)
WriteInt wf3, 12345
CloseFile wf3
of = OpenFile(rw)
Emit "of_read=" + ReadInt(of)
SeekFile of, 0
WriteInt of, 67890
SeekFile of, 0
Emit "of_write=" + ReadInt(of)
CloseFile of
DeleteFile rw

CloseFile out
End
"""


def strings_probe_bb(out_name: str) -> str:
    return f"""
Global out = WriteFile("{out_name}")
Function Emit(s$)
    WriteLine out, s
End Function

s$ = "Hello, Blitz3D!"
Emit "len=" + Len(s)
Emit "left=" + Left(s, 5)
Emit "left0=" + Left(s, 0)
Emit "leftbig=" + Left(s, 999)
Emit "right=" + Right(s, 8)
Emit "right0=" + Right(s, 0)
Emit "rightbig=" + Right(s, 999)
Emit "mid_def=" + Mid(s, 8)
Emit "mid_len=" + Mid(s, 8, 5)
Emit "mid_0=" + Mid(s, 8, 0)
Emit "mid_past=" + Mid(s, 999, 5)
Emit "mid_big=" + Mid(s, 8, 999)
Emit "instr1=" + Instr(s, "Blitz")
Emit "instr_none=" + Instr(s, "XYZ")
Emit "instr_from=" + Instr("ababa", "ba", 3)
Emit "instr_past=" + Instr("abc", "a", 10)
Emit "instr_empty=" + Instr("abc", "")
Emit "instr_empty_past=" + Instr("abc", "", 10)
Emit "rep1=" + Replace("ababa", "ba", "XY")
Emit "rep2=" + Replace("ababa", "a", "")
Emit "rep_empty=" + Replace("", "a", "b")
Emit "upper=" + Upper("aBcDeFzZ123")
Emit "lower=" + Lower("aBcDeFzZ123")
Emit "upper_hi=" + Asc(Upper(Chr(233)))
Emit "lower_hi=" + Asc(Lower(Chr(201)))
Emit "trim1=[" + Trim("  " + Chr(9) + Chr(13) + Chr(10) + "hi there" + Chr(9) + "  ") + "]"
Emit "trim_nbsp_len=" + Len(Trim(Chr(160) + "hi" + Chr(160)))
Emit "trim_ctrl_len=" + Len(Trim(Chr(1) + Chr(31) + "x" + Chr(127)))
Emit "lset1=[" + LSet("hi", 5) + "]"
Emit "lset2=[" + LSet("hello", 3) + "]"
Emit "lset0=[" + LSet("hi", 0) + "]"
Emit "rset1=[" + RSet("hi", 5) + "]"
Emit "rset2=[" + RSet("hello", 3) + "]"
Emit "rset0=[" + RSet("hi", 0) + "]"
Emit "chr_asc=" + Asc(Chr(0)) + "," + Asc(Chr(65)) + "," + Asc(Chr(128)) + "," + Asc(Chr(255)) + "," + Asc(Chr(256)) + "," + Asc(Chr(-1))
Emit "asc_empty=" + Asc("")
Emit "hex=" + Hex(0) + "," + Hex(255) + "," + Hex(-1) + "," + Hex($7FFFFFFF) + "," + Hex($80000000)
Emit "bin=" + Bin(0) + "," + Bin(5) + "," + Bin(-1)
Emit "str0=[" + String("ab", 0) + "]"
Emit "str3=[" + String("ab", 3) + "]"
Emit "strempty=[" + String("", 10) + "]"

; Long strings (64 KB and 256 KB)
big$ = String("AbCdEfGh", 8192)
Emit "big64_len=" + Len(big)
Emit "big64_l=" + Left(big, 8)
Emit "big64_r=" + Right(big, 8)
Emit "big64_m=" + Mid(big, 32769, 8)
Emit "big64_i=" + Instr(big, "GhAb", 32760)
Emit "big64_u=" + Left(Upper(big), 8)
Emit "big64_lo=" + Left(Lower(big), 8)
big256$ = String("0123456789ABCDEF", 16384)
Emit "big256_len=" + Len(big256)
Emit "big256_rep_len=" + Len(Replace(big256, "ABCD", "123456"))

; Long string file roundtrip
lf$ = "{out_name}_long.dat"
wf = WriteFile(lf)
WriteString wf, big
WriteLine wf, big256
CloseFile wf
rf = ReadFile(lf)
rs$ = ReadString(rf)
rl$ = ReadLine(rf)
CloseFile rf
DeleteFile lf
Emit "rt_str=" + (rs = big) + "," + Len(rs)
Emit "rt_line=" + (rl = big256) + "," + Len(rl)

CloseFile out
End
"""


ERROR_PROBES: list[tuple[str, str]] = [
    ("freebank_0", "FreeBank 0\nEnd\n"),
    ("freebank_unknown", "FreeBank 999999\nEnd\n"),
    ("freebank_double", "b = CreateBank(4)\nFreeBank b\nFreeBank b\nEnd\n"),
    ("peekbyte_0", "x = PeekByte(0, 0)\nEnd\n"),
    ("peekbyte_freed", "b = CreateBank(4)\nFreeBank b\nx = PeekByte(b, 0)\nEnd\n"),
    ("peekbyte_oob_neg", "b = CreateBank(4)\nx = PeekByte(b, -1)\nEnd\n"),
    ("peekbyte_oob_pos", "b = CreateBank(4)\nx = PeekByte(b, 4)\nEnd\n"),
    ("pokeint_partial_oob", "b = CreateBank(4)\nPokeInt b, 2, 1\nEnd\n"),
    ("closefile_0", "CloseFile 0\nEnd\n"),
    ("closefile_unknown", "CloseFile 999999\nEnd\n"),
    ("closefile_double", 'f = WriteFile("tmp_cf.dat")\nCloseFile f\nCloseFile f\nDeleteFile "tmp_cf.dat"\nEnd\n'),
    ("readbyte_0", "x = ReadByte(0)\nEnd\n"),
    ("readbyte_closed", 'f = WriteFile("tmp_rb.dat")\nCloseFile f\nx = ReadByte(f)\nEnd\n'),
    ("closedir_0", "CloseDir 0\nEnd\n"),
    ("closedir_unknown", "CloseDir 999999\nEnd\n"),
    ("nextfile_unknown", "x$ = NextFile(999999)\nEnd\n"),
    ("freetimer_0", "FreeTimer 0\nEnd\n"),
    ("freetimer_unknown", "FreeTimer 999999\nEnd\n"),
    ("waittimer_unknown", "x = WaitTimer(999999)\nEnd\n"),
    ("mid_zero", 'x$ = Mid("abc", 0)\nEnd\n'),
    ("left_neg", 'x$ = Left("abc", -1)\nEnd\n'),
    ("instr_zero", 'x = Instr("abc", "a", 0)\nEnd\n'),
    ("replace_empty_find", 'x$ = Replace("abc", "", "z")\nEnd\n'),
    ("array_oob", "Dim a(3)\na(4) = 1\nEnd\n"),
    ("data_exhaust", "Read x\nData 1\nRead y\nEnd\n"),
    ("runtime_error_cmd", 'RuntimeError "boom-msg"\nEnd\n'),
]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--report", type=Path, help="Optional JSON report path")
    parser.add_argument("--only", choices=["all", "banks", "files", "strings", "errors"], default="all")
    args = parser.parse_args()

    if not DEFAULT_BLITZ_HOME:
        print("SKIPPED: BLITZ3D_HOME is not set.")
        return 0
    blitz_home = Path(DEFAULT_BLITZ_HOME)
    if not (blitz_home / "bin" / "blitzcc.exe").exists():
        print(f"SKIPPED: blitzcc.exe not found under BLITZ3D_HOME={blitz_home}")
        return 0

    results: list[CaseResult] = []
    with tempfile.TemporaryDirectory(prefix="blitzcs_rt_parity_") as tmp:
        tmp_path = Path(tmp)
        orig_dir = tmp_path / "orig"
        cs_dir = tmp_path / "cs"
        orig_dir.mkdir()
        cs_dir.mkdir()
        catalog = tmp_path / "runtime_catalog.json"
        print("Building minimal BlitzCS runtime catalog...")
        build_blitzcs_catalog(catalog)

        def run_pair(name: str, make_src: Callable[[str], str], known_diffs: dict[str, str] | None = None) -> None:
            o_exit, o_out, o_dlg, o_err = run_original_blitz3d(
                blitz_home, make_src(f"{name}.out"), orig_dir, name, debug=False
            )
            c_exit, c_out, c_err = run_blitzcs(catalog, make_src(f"{name}.out"), cs_dir, name)
            raw_diffs = compare_lines(o_out, c_out)
            unexpected: list[str] = []
            deliberate: list[str] = []
            for d in raw_diffs:
                key = d.split("orig='", 1)[1].split("=", 1)[0] if "orig='" in d and "=" in d else ""
                if known_diffs and key in known_diffs:
                    deliberate.append(f"{d} [{known_diffs[key]}]")
                else:
                    unexpected.append(d)
            if o_err:
                unexpected.insert(0, f"orig_err={o_err}")
            if o_dlg:
                unexpected.insert(0, f"orig_dialog={o_dlg}")
            if c_exit != 0:
                unexpected.insert(0, f"blitzcs_exit={c_exit}: {c_err}")
            status = "pass" if not unexpected and not deliberate and o_exit == 0 and c_exit == 0 else (
                "deliberate_diff" if not unexpected and deliberate and o_exit == 0 and c_exit == 0 else "fail"
            )
            results.append(CaseResult(name, status, o_exit, c_exit, unexpected + deliberate, "", o_out, c_out))
            print(f"[{status.upper()}] {name}" + (f" ({len(unexpected)} unexpected, {len(deliberate)} deliberate)" if (unexpected or deliberate) else ""))
            for d in (unexpected + deliberate)[:20]:
                print(f"   {d}")

        if args.only in ("all", "banks"):
            run_pair("banks", banks_probe_bb)
        if args.only in ("all", "files"):
            run_pair(
                "files",
                lambda out_n: files_probe_bb(out_n, "rt_probe"),
                known_diffs={
                    "seek_neg": "Blitz3D V1.118 CRT leaves FilePos at 512 buffer boundary after failed negative SeekFile(-5)",
                    "cs_size": "Blitz3D V1.118 CopyStream copies 0 bytes on file streams even after Eof()",
                },
            )
        if args.only in ("all", "strings"):
            run_pair("strings", strings_probe_bb)

        if args.only in ("all", "errors"):
            print("\n--- Runtime error probes (Blitz3D -d vs release vs BlitzCS) ---")
            for name, src in ERROR_PROBES:
                if name == "replace_empty_find":
                    # Original Blitz3D loops forever on Replace("abc", "", "z") per docs/legacy-strings.
                    c_exit, _, c_err = run_blitzcs(catalog, src, cs_dir, f"err_{name}")
                    print(f"[INFO] {name}: orig=<infinite loop per Blitz3D source>, cs_exit={c_exit}, cs_err={c_err.splitlines()[0] if c_err else ''}")
                    results.append(
                        CaseResult(f"err_{name}", "deliberate_diff", None, c_exit, [], "original hangs; BlitzCS throws", "", c_err)
                    )
                    continue
                d_exit, _, d_dlg, d_err = run_original_blitz3d(
                    blitz_home, src, orig_dir, f"err_{name}_d", debug=True, timeout_s=5.0
                )
                r_exit, _, r_dlg, r_err = run_original_blitz3d(
                    blitz_home, src, orig_dir, f"err_{name}_r", debug=False, timeout_s=5.0
                )
                c_exit, _, c_err = run_blitzcs(catalog, src, cs_dir, f"err_{name}", timeout_s=10.0)
                c_line = c_err.splitlines()[0] if c_err else ""
                print(
                    f"[ERR] {name:20s} | orig(-d): exit={d_exit} dlg={d_dlg!r} | orig(rel): exit={r_exit} dlg={r_dlg!r} | cs: exit={c_exit} err={c_line!r}"
                )
                results.append(
                    CaseResult(
                        f"err_{name}",
                        "info",
                        d_exit,
                        c_exit,
                        [],
                        f"orig_debug_dlg={d_dlg!r}; orig_rel_exit={r_exit}; orig_rel_dlg={r_dlg!r}",
                        d_dlg,
                        c_line,
                    )
                )

    if args.report:
        args.report.parent.mkdir(parents=True, exist_ok=True)
        args.report.write_text(json.dumps([asdict(r) for r in results], indent=2), encoding="utf-8")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
