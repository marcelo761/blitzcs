#!/usr/bin/env python3
"""Compile, optionally execute, and compare Blitz3D SDK corpus (samples, Games, tutorials)
between original Blitz3D V1.118 (blitzcc.exe) and BlitzCS (Win64 catalog).

All temporary builds, copies, and screenshots go under artifacts/tmp/ (or --work-dir).
"""

from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wintypes
import hashlib
import json
import os
import re
import shutil
import subprocess
import tempfile
import time
from pathlib import Path
from typing import Any

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_CLI = REPO_ROOT / "src" / "BlitzCS.CLI" / "bin" / "Release" / "net10.0" / "BlitzCS.CLI.dll"
DEFAULT_CATALOG = REPO_ROOT / "artifacts" / "windows-runtime-catalog" / "Win64.json"
CORPUS_DIRS = ("samples", "Games", "tutorials")
MAX_RGB_MAE = 2.0
MAX_HIGH_DIFF_PERCENT = 1.0

INCLUDE_RE = re.compile(r'^\s*Include\s+"([^"]+)"', re.IGNORECASE)
STATEMENTS_RE = re.compile(r'(?:[^":\n]|"[^"\n]*"?)+')
GRAPHICS_RE = re.compile(r'^\s*Graphics(3D)?\b', re.IGNORECASE | re.MULTILINE)
def strip_comments(text: str) -> str:
    # Remove ; comments outside double quotes (simple line-based scanner).
    out = []
    for line in text.splitlines():
        in_str = False
        cut = len(line)
        for i, ch in enumerate(line):
            if ch == '"':
                in_str = not in_str
            elif ch == ";" and not in_str:
                cut = i
                break
        out.append(line[:cut])
    return "\n".join(out)


def read_bb_text(path: Path) -> str:
    raw = path.read_bytes()
    try:
        return raw.decode("cp1252")
    except UnicodeDecodeError:
        return raw.decode("utf-8", errors="replace")


def _has_doc_only_banner(text: str) -> bool:
    return bool(re.search(r"don't try to run this", text, re.IGNORECASE))


def _resolve_include(base_dir: Path, inc: str) -> Path | None:
    target = (base_dir / inc.replace("\\", "/")).resolve()
    if target.exists():
        return target
    if target.parent.is_dir():
        for child in target.parent.iterdir():
            if child.name.casefold() == target.name.casefold():
                return child.resolve()
    return None


def _collect_include_text(path: Path, seen: set[Path] | None = None) -> str:
    seen = seen if seen is not None else set()
    rp = path.resolve()
    if rp in seen or not rp.is_file():
        return ""
    seen.add(rp)
    text = strip_comments(read_bb_text(rp))
    chunks = []
    for statement in STATEMENTS_RE.finditer(text):
        if include := INCLUDE_RE.match(statement[0]):
            target = _resolve_include(rp.parent, include[1])
            if target is not None:
                chunks.append(read_bb_text(target))
                chunks.append(_collect_include_text(target, seen))
    return "\n".join(chunks)


def discover_corpus(sdk: Path) -> list[dict[str, Any]]:
    all_files: list[Path] = []
    for folder in CORPUS_DIRS:
        root = sdk / folder
        if root.is_dir():
            all_files.extend(sorted(root.rglob("*.bb")))

    included_targets: set[Path] = set()
    meta: dict[Path, dict[str, Any]] = {}
    for p in all_files:
        raw_text = read_bb_text(p)
        text = strip_comments(raw_text)
        includes = [
            include[1]
            for statement in STATEMENTS_RE.finditer(text)
            if (include := INCLUDE_RE.match(statement[0]))
        ]
        for inc in includes:
            target = _resolve_include(p.parent, inc)
            if target is not None:
                included_targets.add(target)
        inc_text = _collect_include_text(p)
        combined = text + "\n" + inc_text
        launcher = "none"
        if re.search(r"use windowed mode\?", combined, re.IGNORECASE):
            launcher = "console"
        elif re.search(r"\[return\] to begin", inc_text, re.IGNORECASE):
            launcher = "gui"
        meta[p.resolve()] = {
            "includes": includes,
            "hasGraphics": bool(GRAPHICS_RE.search(combined)),
            "hasGraphics3D": bool(re.search(r"^\s*Graphics3D\b", combined, re.IGNORECASE | re.MULTILINE)),
            "usesInput": bool(re.search(r"\bInput\s*\(|\bInput\$\s*\(", text, re.IGNORECASE)),
            "usesWaitKey": bool(re.search(r"\bWaitKey\b", text, re.IGNORECASE)),
            "launcher": launcher,
            "docOnly": _has_doc_only_banner(raw_text),
            "lines": len(text.splitlines()),
            "hasCode": bool(text.strip()),
        }

    items: list[dict[str, Any]] = []
    for p in all_files:
        rp = p.resolve()
        rel = p.relative_to(sdk).as_posix()
        info = meta[rp]
        category = rel.split("/", 1)[0]
        is_included = rp in included_targets
        kind = (
            "include_only" if is_included
            else "documentation" if (not info["hasCode"] or info["docOnly"])
            else "entrypoint"
        )
        items.append(
            {
                "rel": rel,
                "category": category,
                "path": str(rp),
                "kind": kind,
                **info,
            }
        )
    return items


def first_line(text: str) -> str:
    for line in text.splitlines():
        s = line.strip()
        if s:
            return s[:300]
    return ""


def slugify(rel: str) -> str:
    digest = hashlib.sha256(rel.encode("utf-8")).hexdigest()[:12]
    return f"{digest}-{re.sub(r'[^A-Za-z0-9._-]+', '_', Path(rel).stem)[:40]}"


def compile_original(sdk: Path, item: dict[str, Any], out_dir: Path, timeout: float) -> dict[str, Any]:
    src = Path(item["path"])
    out_exe = out_dir / f"{slugify(item['rel'])}.orig.exe"
    blitzcc = sdk / "bin" / "blitzcc.exe"
    env = os.environ.copy()
    env["blitzpath"] = str(sdk)
    t0 = time.monotonic()
    try:
        res = subprocess.run(
            [str(blitzcc), "+q", "-o", str(out_exe), str(src)],
            cwd=str(src.parent),
            env=env,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=timeout,
            check=False,
        )
        ok = res.returncode == 0 and out_exe.is_file() and out_exe.stat().st_size > 0
        out_text = (res.stdout or "") + "\n" + (res.stderr or "")
        return {
            "ok": ok,
            "exitCode": res.returncode,
            "durationSec": round(time.monotonic() - t0, 3),
            "exe": str(out_exe) if ok else None,
            "diagnostic": "" if ok else first_line(out_text),
            "output": out_text.strip()[:2000],
            "timedOut": False,
        }
    except subprocess.TimeoutExpired:
        return {
            "ok": False,
            "exitCode": None,
            "durationSec": round(time.monotonic() - t0, 3),
            "exe": None,
            "diagnostic": "timeout",
            "output": "",
            "timedOut": True,
        }


def compile_blitzcs(
    item: dict[str, Any],
    cli_dll: Path,
    catalog: Path,
    out_dir: Path,
    timeout: float,
) -> dict[str, Any]:
    src = Path(item["path"])
    sub = out_dir / slugify(item["rel"])
    sub.mkdir(parents=True, exist_ok=True)
    out_dll = sub / "prog.dll"
    t0 = time.monotonic()
    try:
        res = subprocess.run(
            [
                "dotnet",
                str(cli_dll),
                "build",
                str(src),
                "-o",
                str(out_dll),
                "--externals",
                str(catalog),
                "--target",
                "windows-x64",
            ],
            cwd=str(src.parent),
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=timeout,
            check=False,
        )
        ok = res.returncode == 0 and out_dll.is_file() and out_dll.stat().st_size > 0
        out_text = (res.stdout or "") + "\n" + (res.stderr or "")
        return {
            "ok": ok,
            "exitCode": res.returncode,
            "durationSec": round(time.monotonic() - t0, 3),
            "dll": str(out_dll) if ok else None,
            "diagnostic": "" if ok else first_line(res.stderr or res.stdout),
            "output": out_text.strip()[:3000],
            "timedOut": False,
        }
    except subprocess.TimeoutExpired:
        return {
            "ok": False,
            "exitCode": None,
            "durationSec": round(time.monotonic() - t0, 3),
            "dll": None,
            "diagnostic": "timeout",
            "output": "",
            "timedOut": True,
        }


# --- Win32 window screenshot helper ---
def _post_key(user32: Any, hwnd: int, vk: int, ch: int | None, scan: int) -> bool:
    lparam_down = 1 | (scan << 16)
    lparam_up = 1 | (scan << 16) | (1 << 30) | (1 << 31)
    ok = bool(user32.PostMessageW(hwnd, 0x0100, vk, lparam_down))
    if ch is not None:
        ok = bool(user32.PostMessageW(hwnd, 0x0102, ch, lparam_down)) and ok
    ok = bool(user32.PostMessageW(hwnd, 0x0101, vk, lparam_up)) and ok
    return ok


def _capture_pid_window_bmp(pid: int, out_bmp: Path, send_keys: str = "") -> dict[str, Any]:
    """Capture the client area of the largest visible window owned by the process.

    Prefers PrintWindow(PW_CLIENTONLY | PW_RENDERFULLCONTENT) so D3D11/DXGI and DirectDraw
    windows can be captured without stealing foreground focus from other processes.
    Falls back to desktop BitBlt only when the window is foreground and inside the primary display.
    """
    user32 = ctypes.windll.user32
    gdi32 = ctypes.windll.gdi32
    SRCCOPY = 0x00CC0020
    BI_RGB = 0
    DIB_RGB_COLORS = 0
    PW_CLIENTONLY = 0x1
    PW_RENDERFULLCONTENT = 0x2

    class RECT(ctypes.Structure):
        _fields_ = [("left", ctypes.c_long), ("top", ctypes.c_long), ("right", ctypes.c_long), ("bottom", ctypes.c_long)]

    class BITMAPINFOHEADER(ctypes.Structure):
        _fields_ = [
            ("biSize", wintypes.DWORD),
            ("biWidth", ctypes.c_long),
            ("biHeight", ctypes.c_long),
            ("biPlanes", wintypes.WORD),
            ("biBitCount", wintypes.WORD),
            ("biCompression", wintypes.DWORD),
            ("biSizeImage", wintypes.DWORD),
            ("biXPelsPerMeter", ctypes.c_long),
            ("biYPelsPerMeter", ctypes.c_long),
            ("biClrUsed", wintypes.DWORD),
            ("biClrImportant", wintypes.DWORD),
        ]

    hwnd_type, dc_type, obj_type = wintypes.HWND, wintypes.HDC, wintypes.HGDIOBJ
    signatures = (
        (user32.IsWindowVisible, wintypes.BOOL, hwnd_type),
        (user32.GetWindowThreadProcessId, wintypes.DWORD, hwnd_type, ctypes.POINTER(wintypes.DWORD)),
        (user32.GetClientRect, wintypes.BOOL, hwnd_type, ctypes.POINTER(RECT)),
        (user32.GetClassNameW, ctypes.c_int, hwnd_type, wintypes.LPWSTR, ctypes.c_int),
        (user32.GetWindowTextW, ctypes.c_int, hwnd_type, wintypes.LPWSTR, ctypes.c_int),
        (user32.GetForegroundWindow, hwnd_type),
        (user32.ClientToScreen, wintypes.BOOL, hwnd_type, ctypes.POINTER(wintypes.POINT)),
        (user32.GetSystemMetrics, ctypes.c_int, ctypes.c_int),
        (user32.PostMessageW, wintypes.BOOL, hwnd_type, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM),
        (user32.PrintWindow, wintypes.BOOL, hwnd_type, dc_type, wintypes.UINT),
        (user32.GetDC, dc_type, hwnd_type),
        (user32.ReleaseDC, ctypes.c_int, hwnd_type, dc_type),
        (gdi32.CreateCompatibleDC, dc_type, dc_type),
        (gdi32.CreateCompatibleBitmap, wintypes.HBITMAP, dc_type, ctypes.c_int, ctypes.c_int),
        (gdi32.SelectObject, obj_type, dc_type, obj_type),
        (gdi32.DeleteObject, wintypes.BOOL, obj_type),
        (gdi32.DeleteDC, wintypes.BOOL, dc_type),
        (gdi32.BitBlt, wintypes.BOOL, dc_type, ctypes.c_int, ctypes.c_int, ctypes.c_int,
         ctypes.c_int, dc_type, ctypes.c_int, ctypes.c_int, wintypes.DWORD),
        (gdi32.GetDIBits, ctypes.c_int, dc_type, wintypes.HBITMAP, wintypes.UINT,
         wintypes.UINT, ctypes.c_void_p, ctypes.POINTER(BITMAPINFOHEADER), wintypes.UINT),
    )
    for function, result_type, *argument_types in signatures:
        function.restype = result_type
        function.argtypes = argument_types

    dialogs: list[str] = []
    candidates: list[tuple[int, int, int, int, str]] = []

    WNDENUMPROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

    user32.EnumWindows.argtypes = [WNDENUMPROC, wintypes.LPARAM]
    user32.EnumWindows.restype = wintypes.BOOL

    def enum_cb(hwnd: int, _lp: int) -> bool:
        if not user32.IsWindowVisible(hwnd):
            return True
        win_pid = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(win_pid))
        if win_pid.value != pid:
            return True
        rect = RECT()
        user32.GetClientRect(hwnd, ctypes.byref(rect))
        w = rect.right - rect.left
        h = rect.bottom - rect.top
        if w < 16 or h < 16:
            return True
        buf = ctypes.create_unicode_buffer(256)
        user32.GetWindowTextW(hwnd, buf, 256)
        class_name = ctypes.create_unicode_buffer(64)
        user32.GetClassNameW(hwnd, class_name, len(class_name))
        if class_name.value == "#32770":
            dialogs.append(buf.value)
        else:
            candidates.append((w * h, hwnd, w, h, buf.value))
        return True

    user32.EnumWindows(WNDENUMPROC(enum_cb), 0)
    if dialogs:
        return {"captured": False, "reason": "modal_dialog", "titles": dialogs}
    if not candidates:
        return {"captured": False, "reason": "no_visible_window"}
    candidates.sort(reverse=True)
    _, hwnd, w, h, title = candidates[0]

    if send_keys:
        ok = True
        if send_keys == "y_enter":
            ok = _post_key(user32, hwnd, 0x59, ord("y"), 0x15) and ok
            time.sleep(0.05)
            ok = _post_key(user32, hwnd, 0x0D, 0x0D, 0x1C) and ok
        elif send_keys == "enter":
            ok = _post_key(user32, hwnd, 0x0D, 0x0D, 0x1C) and ok
        return {"captured": False, "keyPosted": ok}

    hdc_win = user32.GetDC(hwnd)
    if not hdc_win:
        return {"captured": False, "reason": "getdc_failed"}
    hdc_mem = gdi32.CreateCompatibleDC(hdc_win)
    hbmp = gdi32.CreateCompatibleBitmap(hdc_win, w, h)
    old = None
    try:
        if not hdc_mem or not hbmp:
            return {"captured": False, "reason": "bitmap_allocation_failed"}
        old = gdi32.SelectObject(hdc_mem, hbmp)
        if not old:
            return {"captured": False, "reason": "select_object_failed"}
        method = "print_window"
        ok_grab = bool(user32.PrintWindow(hwnd, hdc_mem, PW_CLIENTONLY | PW_RENDERFULLCONTENT))
        bih = BITMAPINFOHEADER()
        bih.biSize = ctypes.sizeof(BITMAPINFOHEADER)
        bih.biWidth = w
        bih.biHeight = -h
        bih.biPlanes = 1
        bih.biBitCount = 32
        bih.biCompression = BI_RGB
        pixels = ctypes.create_string_buffer(w * h * 4)
        gdi32.SelectObject(hdc_mem, old)
        old = None
        got_bits = ok_grab and gdi32.GetDIBits(hdc_mem, hbmp, 0, h, pixels, ctypes.byref(bih), DIB_RGB_COLORS) == h
        raw = pixels.raw if got_bits else b""
        is_black = not got_bits or not any(raw[0::4] + raw[1::4] + raw[2::4])
        if is_black and user32.GetForegroundWindow() == hwnd:
            point = wintypes.POINT()
            if (user32.ClientToScreen(hwnd, ctypes.byref(point))
                    and point.x >= 0 and point.y >= 0
                    and point.x + w <= user32.GetSystemMetrics(0)
                    and point.y + h <= user32.GetSystemMetrics(1)):
                desktop = user32.GetDC(None)
                if desktop:
                    try:
                        old = gdi32.SelectObject(hdc_mem, hbmp)
                        if old and gdi32.BitBlt(hdc_mem, 0, 0, w, h, desktop, point.x, point.y, SRCCOPY):
                            gdi32.SelectObject(hdc_mem, old)
                            old = None
                            if gdi32.GetDIBits(hdc_mem, hbmp, 0, h, pixels, ctypes.byref(bih), DIB_RGB_COLORS) == h:
                                raw = pixels.raw
                                is_black = not any(raw[0::4] + raw[1::4] + raw[2::4])
                                method = "bitblt"
                    finally:
                        user32.ReleaseDC(None, desktop)
        if not raw:
            return {"captured": False, "reason": "printwindow_failed"}
        if is_black:
            return {"captured": False, "reason": "black_client_area", "width": w, "height": h, "title": title}
        # Write 24-bit BMP without external dependencies.
        row_stride = (w * 3 + 3) & ~3
        img_bytes = bytearray(row_stride * h)
        for y in range(h):
            src_off = y * w * 4
            dst_off = (h - 1 - y) * row_stride
            for x in range(w):
                si = src_off + x * 4
                di = dst_off + x * 3
                img_bytes[di] = raw[si]
                img_bytes[di + 1] = raw[si + 1]
                img_bytes[di + 2] = raw[si + 2]
        file_size = 54 + len(img_bytes)
        header = bytearray(54)
        header[0:2] = b"BM"
        header[2:6] = file_size.to_bytes(4, "little")
        header[10:14] = (54).to_bytes(4, "little")
        header[14:18] = (40).to_bytes(4, "little")
        header[18:22] = w.to_bytes(4, "little", signed=True)
        header[22:26] = h.to_bytes(4, "little", signed=True)
        header[26:28] = (1).to_bytes(2, "little")
        header[28:30] = (24).to_bytes(2, "little")
        header[34:38] = len(img_bytes).to_bytes(4, "little")
        out_bmp.parent.mkdir(parents=True, exist_ok=True)
        out_bmp.write_bytes(bytes(header) + bytes(img_bytes))
        return {"captured": True, "width": w, "height": h, "title": title, "method": method, "path": str(out_bmp)}
    finally:
        if old:
            gdi32.SelectObject(hdc_mem, old)
        if hbmp:
            gdi32.DeleteObject(hbmp)
        if hdc_mem:
            gdi32.DeleteDC(hdc_mem)
        user32.ReleaseDC(hwnd, hdc_win)


def load_bmp_rgb(path: Path) -> tuple[int, int, bytes] | None:
    if not path.is_file():
        return None
    data = path.read_bytes()
    if len(data) < 54 or data[:2] != b"BM":
        return None
    offset = int.from_bytes(data[10:14], "little")
    w = int.from_bytes(data[18:22], "little", signed=True)
    h = int.from_bytes(data[22:26], "little", signed=True)
    bpp = int.from_bytes(data[28:30], "little")
    if bpp != 24 or w <= 0 or h == 0:
        return None
    top_down = h < 0
    h = abs(h)
    stride = (w * 3 + 3) & ~3
    if offset < 54 or offset + stride * h > len(data) or data[30:34] != bytes(4):
        return None
    out = bytearray(w * h * 3)
    for y in range(h):
        sy = y if top_down else (h - 1 - y)
        s = offset + sy * stride
        d = y * w * 3
        row = data[s : s + w * 3]
        # BGR -> RGB
        out[d : d + w * 3 : 3] = row[2::3]
        out[d + 1 : d + w * 3 : 3] = row[1::3]
        out[d + 2 : d + w * 3 : 3] = row[0::3]
    return w, h, bytes(out)


def compare_bmps(orig_path: Path, bcs_path: Path) -> dict[str, Any]:
    a = load_bmp_rgb(orig_path)
    b = load_bmp_rgb(bcs_path)
    if a is None or b is None:
        return {"compared": False}
    wa, ha, pa = a
    wb, hb, pb = b

    def stats(w: int, h: int, p: bytes) -> tuple[float, float]:
        step = max(1, (w * h) // 40000)
        vals = []
        for i in range(0, w * h, step):
            o = i * 3
            vals.append(0.299 * p[o] + 0.587 * p[o + 1] + 0.114 * p[o + 2])
        mean = sum(vals) / max(1, len(vals))
        var = sum((v - mean) ** 2 for v in vals) / max(1, len(vals))
        return round(mean, 2), round(var ** 0.5, 2)

    mean_a, std_a = stats(wa, ha, pa)
    mean_b, std_b = stats(wb, hb, pb)

    # Sample on a fixed 128x96 grid so mismatched window sizes still compare meaningfully.
    gw, gh = 128, 96
    mae_sum = 0.0
    diff_gt_16 = 0
    total = gw * gh
    for gy in range(gh):
        ya = gy * ha // gh
        yb = gy * hb // gh
        for gx in range(gw):
            xa = gx * wa // gw
            xb = gx * wb // gw
            oa = (ya * wa + xa) * 3
            ob = (yb * wb + xb) * 3
            d = (abs(pa[oa] - pb[ob]) + abs(pa[oa + 1] - pb[ob + 1]) + abs(pa[oa + 2] - pb[ob + 2])) / 3.0
            mae_sum += d
            if d > 16.0:
                diff_gt_16 += 1
    mae = mae_sum / total
    high_diff_percent = 100.0 * diff_gt_16 / total
    return {
        "compared": True,
        "withinTolerance": (wa, ha) == (wb, hb) and mae <= MAX_RGB_MAE
        and high_diff_percent <= MAX_HIGH_DIFF_PERCENT,
        "origSize": [wa, ha],
        "bcsSize": [wb, hb],
        "origLumaMean": mean_a,
        "origLumaStd": std_a,
        "bcsLumaMean": mean_b,
        "bcsLumaStd": std_b,
        "mae": round(mae, 2),
        "pctDiffGt16": round(high_diff_percent, 2),
    }


def _run_and_capture(
    cmd: list[str],
    cwd: Path,
    env: dict[str, str],
    wait_sec: float,
    screenshot_path: Path,
    send_enter: bool = False,
    stdin_payload: bytes | None = None,
    window_keys: str = "",
) -> dict[str, Any]:
    t0 = time.monotonic()
    capture: dict[str, Any] = {"captured": False, "reason": "process_exited_before_capture"}
    key_posted = False
    deadline = t0 + wait_sec
    keys_to_send = window_keys or ("enter" if send_enter else "")
    key_delay = 0.8 if keys_to_send == "y_enter" else wait_sec / 3
    capture_start = min(wait_sec * 0.6, max(1.0, wait_sec - 0.6))
    with tempfile.TemporaryFile() as stdout, tempfile.TemporaryFile() as stderr:
        proc = subprocess.Popen(
            cmd, cwd=cwd, env=env,
            stdin=subprocess.PIPE if stdin_payload is not None else subprocess.DEVNULL,
            stdout=stdout, stderr=stderr,
            creationflags=subprocess.CREATE_NO_WINDOW,
        )
        if stdin_payload is not None and proc.stdin is not None:
            try:
                proc.stdin.write(stdin_payload)
                proc.stdin.flush()
                proc.stdin.close()
            except OSError:
                pass
        try:
            while proc.poll() is None and time.monotonic() < deadline:
                elapsed = time.monotonic() - t0
                if keys_to_send and not key_posted and elapsed >= key_delay:
                    probe = _capture_pid_window_bmp(proc.pid, screenshot_path, send_keys=keys_to_send)
                    if probe.get("reason") == "modal_dialog":
                        capture = probe
                        break
                    key_posted |= probe.get("keyPosted", False)
                if not capture.get("captured") and elapsed >= capture_start:
                    capture = _capture_pid_window_bmp(proc.pid, screenshot_path)
                    if capture.get("reason") == "modal_dialog":
                        break
                time.sleep(0.15)
            exit_code = proc.poll()
            alive_at_cutoff = exit_code is None and time.monotonic() >= deadline
        finally:
            if proc.poll() is None:
                # Use the handle of the child we own. A separate taskkill process
                # can fail to reopen it and leave its working directory locked.
                proc.kill()
                proc.wait(timeout=5)
        stdout.seek(0)
        stderr.seek(0)
        return {
            "exitCode": exit_code,
            "aliveAtCutoff": alive_at_cutoff,
            "durationSec": round(time.monotonic() - t0, 3),
            "stdout": stdout.read(2000).decode("utf-8", errors="replace").strip(),
            "stderr": stderr.read(2000).decode("utf-8", errors="replace").strip(),
            "capture": capture,
            "enterPosted": key_posted,
        }


def run_corpus_pair(
    sdk: Path, item: dict[str, Any], work_root: Path, shot_dir: Path, wait_sec: float,
) -> dict[str, Any]:
    slug = slugify(item["rel"])
    env = os.environ.copy()
    result: dict[str, Any] = {}
    compile_results = item["compile"]
    launcher = item.get("launcher", "none")
    stdin_bcs = (
        b"10\ny\n" if launcher == "console" and item["rel"].endswith("/collide.bb")
        else b"10\n" if item["rel"].endswith("/collide.bb")
        else b"y\n" if launcher == "console"
        else b"\n" if item["usesInput"]
        else None
    )
    commands = {
        "original": (
            [compile_results["original"]["exe"]],
            None,
            "y_enter" if launcher == "console" else ("enter" if launcher == "gui" or item["usesWaitKey"] else ""),
        ),
        "blitzcs": (
            ["dotnet", compile_results["blitzcs"]["dll"]],
            stdin_bcs,
            "enter" if launcher == "gui" or item["usesWaitKey"] else "",
        ),
    }
    screenshots = {}
    for engine, (command, stdin_payload, window_keys) in commands.items():
        # Use independently writable copies with the same relative media paths.
        with tempfile.TemporaryDirectory(prefix=f"{slug}-{engine}-", dir=work_root) as temp:
            mirror = Path(temp) / "sdk"
            shutil.copytree(sdk, mirror)
            env["blitzpath"] = str(mirror)
            screenshot = shot_dir / f"{slug}.{engine}.bmp"
            result[engine] = _run_and_capture(
                command, (mirror / item["rel"]).parent, env, wait_sec, screenshot,
                stdin_payload=stdin_payload,
                window_keys=window_keys,
            )
            if result[engine]["capture"].get("captured"):
                screenshots[engine] = screenshot
    if len(screenshots) == 2:
        result["imageDiff"] = compare_bmps(screenshots["original"], screenshots["blitzcs"])
    return result


def runtime_failed(observation: dict[str, Any]) -> bool:
    return (
        observation["exitCode"] not in (None, 0)
        or observation["capture"].get("reason") == "modal_dialog"
        # The .NET host can still be in Windows error reporting at the cutoff.
        or observation["stderr"].startswith("Unhandled exception.")
    )


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sdk", type=Path, default=os.environ.get("BLITZ3D_HOME"))
    parser.add_argument("--cli", type=Path, default=DEFAULT_CLI)
    parser.add_argument("--catalog", type=Path, default=DEFAULT_CATALOG)
    parser.add_argument("--mode", choices=("compile", "run", "both"), default="compile")
    parser.add_argument("--filter", type=str, default="", help="Only process entries whose relative path contains this substring")
    parser.add_argument("--program", action="append", default=[], help="Exact SDK-relative path to process, repeatable")
    parser.add_argument("--entrypoints-only", action="store_true")
    parser.add_argument("--wait-seconds", type=float, default=2.5)
    parser.add_argument("--compile-timeout", type=float, default=30.0)
    parser.add_argument("--compile-report", type=Path, help="Input JSON for --mode run; defaults to --json")
    parser.add_argument("--json", type=Path, default=REPO_ROOT / "artifacts" / "compat_corpus" / "corpus-report.json")
    parser.add_argument("--markdown", type=Path, default=REPO_ROOT / "artifacts" / "compat_corpus" / "corpus-report.md")
    parser.add_argument("--work-dir", type=Path, default=REPO_ROOT / "artifacts" / "tmp")
    args = parser.parse_args()

    if args.sdk is None:
        print("SKIP: set BLITZ3D_HOME to an extracted Blitz3D V1.118 SDK.")
        return 2
    sdk = args.sdk.resolve()
    if not (sdk / "bin" / "blitzcc.exe").is_file():
        print(f"SKIP: BLITZ3D_HOME not found or missing blitzcc.exe: {sdk}")
        return 2

    for folder in CORPUS_DIRS:
        if not (sdk / folder).is_dir():
            parser.error(f"Missing SDK corpus directory: {folder}")
    args.cli = args.cli.resolve()
    args.catalog = args.catalog.resolve()
    for path in (args.cli, args.catalog):
        if not path.is_file():
            parser.error(f"Missing build input: {path}")
    if args.wait_seconds <= 0 or args.compile_timeout <= 0:
        parser.error("Timeouts must be positive.")
    if args.mode != "compile":
        ctypes.windll.user32.SetProcessDPIAware()
    args.work_dir.mkdir(parents=True, exist_ok=True)
    work_dir = Path(tempfile.mkdtemp(prefix="corpus-", dir=args.work_dir.resolve()))
    orig_dir = work_dir / "orig"
    bcs_dir = work_dir / "bcs"
    shot_dir = work_dir / "screenshots"
    orig_dir.mkdir(parents=True, exist_ok=True)
    bcs_dir.mkdir(parents=True, exist_ok=True)
    shot_dir.mkdir(parents=True, exist_ok=True)

    items = discover_corpus(sdk)
    if args.program:
        requested = {path.replace("\\", "/").casefold() for path in args.program}
        if unknown := requested - {item["rel"].casefold() for item in items}:
            parser.error(f"Unknown SDK program paths: {', '.join(sorted(unknown))}")
        items = [item for item in items if item["rel"].casefold() in requested]
    if args.filter:
        items = [i for i in items if args.filter.casefold() in i["rel"].casefold()]
    if args.entrypoints_only:
        items = [i for i in items if i["kind"] == "entrypoint"]

    if not items:
        parser.error("No SDK programs match the selection.")

    print(f"Discovered {len(items)} .bb files in {sdk} (mode={args.mode})")

    if args.mode != "run":
        # The original compiler can use blitzpath/tmp. Keep its writes off the SDK.
        compile_sdk = work_dir / "sdk"
        shutil.copytree(sdk, compile_sdk)

    compiled: list[dict[str, Any]] = []
    if args.mode in ("compile", "both"):
        # blitzcc instances share the SDK's temporary directory.
        for done, item in enumerate(items, 1):
            copied = {**item, "path": str(compile_sdk / item["rel"])}
            original = compile_original(compile_sdk, copied, orig_dir, args.compile_timeout)
            blitzcs = compile_blitzcs(copied, args.cli, args.catalog, bcs_dir, args.compile_timeout)
            compiled.append({**item, "compile": {"original": original, "blitzcs": blitzcs}})
            if done % 10 == 0 or (original["ok"] and not blitzcs["ok"]):
                o_ok = "OK" if original["ok"] else "FAIL"
                b_ok = "OK" if blitzcs["ok"] else "FAIL"
                print(f"  [{done}/{len(items)}] {item['rel']} orig={o_ok} bcs={b_ok} {blitzcs['diagnostic'][:80]}")
        compiled.sort(key=lambda item: item["rel"].casefold())
        if compile_sdk.resolve().parent != work_dir.resolve():
            raise ValueError(f"SDK copy escaped the work directory: {compile_sdk}")
        shutil.rmtree(compile_sdk)
    elif (compile_report := args.compile_report or args.json).is_file():
        prev = json.loads(compile_report.read_text(encoding="utf-8"))
        if Path(prev["sdk"]) != sdk or Path(prev["catalog"]).resolve() != args.catalog:
            parser.error("The compile report belongs to a different SDK or catalog.")
        selected = {item["rel"]: item for item in items}
        compiled = [
            {**selected[item["rel"]], "compile": item["compile"]}
            for item in prev["items"] if item["rel"] in selected
        ]
        for item in compiled:
            for engine, artifact in (("original", "exe"), ("blitzcs", "dll")):
                result = item["compile"][engine]
                if result["ok"] and not Path(result[artifact]).is_file():
                    parser.error(f"Compile output missing for {item['rel']}: {result[artifact]}")
        if {item["rel"] for item in compiled} != selected.keys():
            parser.error("The compile report does not cover the requested programs.")
    else:
        raise SystemExit("--mode run requires an existing compile report")

    # Stage 2: run sequentially (real GPU window + focus/screenshot safety)
    if args.mode in ("run", "both"):
        runnable = [
            it for it in compiled
            if it["kind"] == "entrypoint"
            and it["compile"]["original"]["ok"]
            and it["compile"]["blitzcs"]["ok"]
        ]
        observations_path = work_dir / "observations.jsonl"
        print(f"\nRunning {len(runnable)} runnable entrypoints sequentially (wait={args.wait_seconds}s).")
        print(f"Runtime observations: {observations_path}")
        for idx, it in enumerate(runnable, 1):
            run_res = run_corpus_pair(sdk, it, work_dir, shot_dir, args.wait_seconds)
            it["run"] = run_res
            with observations_path.open("a", encoding="utf-8") as observations:
                observations.write(json.dumps({"program": it["rel"], "run": run_res}) + "\n")
            o = run_res.get("original", {})
            b = run_res.get("blitzcs", {})
            diff = run_res.get("imageDiff", {})
            status = "no comparable frames"
            if runtime_failed(b) or runtime_failed(o):
                status = f"failure: original={runtime_failed(o)}, BlitzCS={runtime_failed(b)}"
            elif diff.get("compared"):
                status = f"MAE={diff['mae']} pct16={diff['pctDiffGt16']}%"
            print(f"  [{idx}/{len(runnable)}] {it['rel']:<52} orig_rc={o.get('exitCode')} bcs_rc={b.get('exitCode')} {status}", flush=True)

    # Compute summary
    orig_ok = [i for i in compiled if i["compile"]["original"]["ok"]]
    both_ok = [i for i in orig_ok if i["compile"]["blitzcs"]["ok"]]
    orig_ok_bcs_fail = [i for i in orig_ok if not i["compile"]["blitzcs"]["ok"]]
    orig_fail_bcs_ok = [i for i in compiled if not i["compile"]["original"]["ok"] and i["compile"]["blitzcs"]["ok"]]
    both_fail = [i for i in compiled if not i["compile"]["original"]["ok"] and not i["compile"]["blitzcs"]["ok"]]

    ran = [i for i in compiled if "run" in i]
    bcs_only_crashes = [
        i for i in ran
        if runtime_failed(i["run"]["blitzcs"]) and not runtime_failed(i["run"]["original"])
    ]
    compared_imgs = [i for i in ran if i["run"].get("imageDiff", {}).get("compared")]
    img_outside_tolerance = [i for i in compared_imgs if not i["run"]["imageDiff"]["withinTolerance"]]

    summary = {
        "totalFiles": len(compiled),
        "entrypoints": sum(1 for i in compiled if i["kind"] == "entrypoint"),
        "includeOnly": sum(1 for i in compiled if i["kind"] == "include_only"),
        "documentation": sum(1 for i in compiled if i["kind"] == "documentation"),
        "originalCompiled": len(orig_ok),
        "bothCompiled": len(both_ok),
        "compileParityPct": round(100.0 * len(both_ok) / max(1, len(orig_ok)), 2),
        "originalOkBlitzcsFail": len(orig_ok_bcs_fail),
        "originalFailBlitzcsOk": len(orig_fail_bcs_ok),
        "bothFailed": len(both_fail),
        "originalCompileTimeouts": sum(i["compile"]["original"]["timedOut"] for i in compiled),
        "executedPairs": len(ran),
        "originalRuntimeFailures": sum(runtime_failed(i["run"]["original"]) for i in ran),
        "blitzcsRuntimeFailures": sum(runtime_failed(i["run"]["blitzcs"]) for i in ran),
        "blitzcsOnlyRuntimeFailures": len(bcs_only_crashes),
        "screenshotsCompared": len(compared_imgs),
        "screenshotsOutsideTolerance": len(img_outside_tolerance),
        "uncomparedRuntimePairs": len(ran) - len(compared_imgs),
    }

    report = {
        "sdk": str(sdk),
        "mode": args.mode,
        "catalog": str(args.catalog),
        "summary": summary,
        "items": compiled,
    }
    args.json.parent.mkdir(parents=True, exist_ok=True)
    args.json.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")

    # Markdown report
    md = [
        "# Blitz3D SDK Corpus Compatibility Report",
        "",
        f"Mode: `{args.mode}` · Catalog: `{args.catalog.name}` · SDK: `Blitz3D-V1.118` (`$BLITZ3D_HOME`)",
        "",
        "## Summary",
        "",
        "| Metric | Value |",
        "| --- | ---: |",
    ]
    for k, v in summary.items():
        md.append(f"| `{k}` | {v} |")

    if orig_ok_bcs_fail:
        md += ["", "## Original Compiled / BlitzCS Failed", "", "| File | Kind | BlitzCS Diagnostic |", "| --- | --- | --- |"]
        for it in orig_ok_bcs_fail:
            diag = it["compile"]["blitzcs"]["diagnostic"].replace("|", "\\|")
            md.append(f"| `{it['rel']}` | `{it['kind']}` | `{diag}` |")

    if bcs_only_crashes:
        md += ["", "## Runtime Failures Only in BlitzCS", "", "| File | Original exit | BlitzCS exit | BlitzCS stderr |", "| --- | ---: | ---: | --- |"]
        for it in bcs_only_crashes:
            err = first_line(it["run"]["blitzcs"].get("stderr", "") or it["run"]["blitzcs"].get("stdout", "")).replace("|", "\\|")
            md.append(f"| `{it['rel']}` | {it['run']['original'].get('exitCode')} | {it['run']['blitzcs'].get('exitCode')} | `{err}` |")

    md += ["", "## Full Program Matrix", "", "| File | Category | Kind | Orig | BlitzCS | Run (orig/bcs) | Visual MAE | Note |", "| --- | --- | --- | --- | --- | --- | --- | --- |"]
    for it in compiled:
        o_s = "OK" if it["compile"]["original"]["ok"] else "FAIL"
        b_s = "OK" if it["compile"]["blitzcs"]["ok"] else "FAIL"
        run_s = "—"
        mae_s = "—"
        note = it["compile"]["blitzcs"]["diagnostic"] if not it["compile"]["blitzcs"]["ok"] else ""
        if "run" in it:
            def run_status(observation: dict[str, Any]) -> str:
                if observation["capture"].get("reason") == "modal_dialog":
                    return "dialog"
                return "alive" if observation["aliveAtCutoff"] else str(observation["exitCode"])

            original = it["run"]["original"]
            blitzcs = it["run"]["blitzcs"]
            run_s = f"{run_status(original)}/{run_status(blitzcs)}"
            diff = it["run"].get("imageDiff", {})
            if diff.get("compared"):
                mae_s = f"{diff['mae']} ({diff['pctDiffGt16']}%)"
            if runtime_failed(blitzcs):
                note = first_line(blitzcs["stderr"] or blitzcs["stdout"]) or str(blitzcs["capture"].get("titles", ""))
        note = note.replace("|", "\\|")[:120]
        md.append(f"| `{it['rel']}` | `{it['category']}` | `{it['kind']}` | {o_s} | {b_s} | {run_s} | {mae_s} | {note} |")

    args.markdown.parent.mkdir(parents=True, exist_ok=True)
    args.markdown.write_text("\n".join(md) + "\n", encoding="utf-8")

    print("\n=== CORPUS SUMMARY ===")
    for k, v in summary.items():
        print(f"  {k:<30} {v}")
    if orig_ok_bcs_fail:
        print(f"\nOriginal OK / BlitzCS FAIL ({len(orig_ok_bcs_fail)}):")
        for it in orig_ok_bcs_fail:
            print(f"  {it['rel']:<55} {it['compile']['blitzcs']['diagnostic']}")
    if bcs_only_crashes:
        print(f"\nBlitzCS-only runtime failures ({len(bcs_only_crashes)}):")
        for it in bcs_only_crashes:
            print(f"  {it['rel']:<55} rc={it['run']['blitzcs'].get('exitCode')} {first_line(it['run']['blitzcs'].get('stderr', ''))}")
    if not orig_ok or orig_ok_bcs_fail or any(i["compile"]["original"]["timedOut"] for i in compiled):
        return 1
    if args.mode != "compile":
        # A timed smoke capture remains inconclusive without deterministic observation points.
        return 1 if bcs_only_crashes or img_outside_tolerance else 3
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
