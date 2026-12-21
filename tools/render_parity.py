#!/usr/bin/env python3
"""Image parity suite comparing BlitzCS (D3D11 or Vulkan) against original Blitz3D V1.118.

Usage:
    python tools/render_parity.py --renderer d3d11
    python tools/render_parity.py --renderer vulkan --filter "3d_fog*"
    python tools/render_parity.py --renderer d3d11 --oracle-dir <cached_dir>
"""

from __future__ import annotations

import argparse
import fnmatch
import json
import math
import os
import shutil
import struct
import subprocess
import sys
import tempfile
import time
from dataclasses import asdict, dataclass
from pathlib import Path
from typing import Optional

REPO_ROOT = Path(__file__).resolve().parent.parent
SCENES_DIR = REPO_ROOT / "tests" / "RenderParity"
MANIFEST_PATH = SCENES_DIR / "manifest.json"
OUT_BMP_NAME = "render_parity_out.bmp"


@dataclass
class BmpImage:
    width: int
    height: int
    pixels: bytearray  # tightly packed RGB24 top-down


@dataclass
class ImageMetrics:
    mae: float
    rmse: float
    psnr_db: float
    max_delta: int
    bad_pixel_ratio: float
    bad_pixel_count: int
    total_pixels: int
    pixel_tolerance: int


@dataclass
class SceneResult:
    name: str
    category: str
    status: str  # pass | fail | skip | error
    reason: str
    oracle_ms: float = 0.0
    blitzcs_ms: float = 0.0
    metrics: Optional[ImageMetrics] = None
    psnr_min: float = 0.0
    bad_ratio_max: float = 0.0
    mae_max: Optional[float] = None


def read_bmp(path: Path) -> BmpImage:
    data = path.read_bytes()
    if len(data) < 54 or data[0:2] != b"BM":
        raise ValueError(f"Not a valid BMP file: {path}")
    pixel_offset = struct.unpack_from("<I", data, 10)[0]
    header_size = struct.unpack_from("<I", data, 14)[0]
    if header_size < 40:
        raise ValueError(f"Unsupported BMP header size {header_size}: {path}")
    width, raw_height = struct.unpack_from("<ii", data, 18)
    planes, bpp, compression = struct.unpack_from("<HHI", data, 26)
    if planes != 1 or bpp not in (24, 32) or compression not in (0, 3):
        raise ValueError(f"Unsupported BMP format planes={planes} bpp={bpp} comp={compression}: {path}")

    top_down = raw_height < 0
    height = abs(raw_height)
    if width <= 0 or height <= 0:
        raise ValueError(f"Invalid BMP dimensions {width}x{height}: {path}")

    bytes_per_pixel = bpp // 8
    row_stride = (width * bytes_per_pixel + 3) & ~3
    out = bytearray(width * height * 3)

    # Check bitfields for 32-bit BI_BITFIELDS (compression == 3)
    r_shift, g_shift, b_shift = 16, 8, 0
    if bpp == 32 and compression == 3 and header_size >= 52:
        r_mask, g_mask, b_mask = struct.unpack_from("<III", data, 54)
        def mask_shift(mask: int) -> int:
            return (mask & -mask).bit_length() - 1 if mask else 0
        if r_mask and g_mask and b_mask:
            r_shift, g_shift, b_shift = mask_shift(r_mask), mask_shift(g_mask), mask_shift(b_mask)

    for y in range(height):
        src_y = y if top_down else (height - 1 - y)
        row_start = pixel_offset + src_y * row_stride
        dst_start = y * width * 3
        if bpp == 24:
            for x in range(width):
                si = row_start + x * 3
                di = dst_start + x * 3
                out[di] = data[si + 2]      # R
                out[di + 1] = data[si + 1]  # G
                out[di + 2] = data[si]      # B
        else:
            for x in range(width):
                val = struct.unpack_from("<I", data, row_start + x * 4)[0]
                di = dst_start + x * 3
                out[di] = (val >> r_shift) & 0xFF
                out[di + 1] = (val >> g_shift) & 0xFF
                out[di + 2] = (val >> b_shift) & 0xFF

    return BmpImage(width=width, height=height, pixels=out)


def compare_images(oracle: BmpImage, actual: BmpImage, pixel_tolerance: int) -> ImageMetrics:
    if oracle.width != actual.width or oracle.height != actual.height:
        raise ValueError(
            f"Image size mismatch: oracle={oracle.width}x{oracle.height}, actual={actual.width}x{actual.height}"
        )
    total_pixels = oracle.width * oracle.height
    total_channels = total_pixels * 3
    sum_abs = 0
    sum_sq = 0
    max_delta = 0
    bad_pixels = 0
    op = oracle.pixels
    ap = actual.pixels
    for p in range(total_pixels):
        i = p * 3
        dr = abs(op[i] - ap[i])
        dg = abs(op[i + 1] - ap[i + 1])
        db = abs(op[i + 2] - ap[i + 2])
        sum_abs += dr + dg + db
        sum_sq += dr * dr + dg * dg + db * db
        m = dr if dr >= dg else dg
        if db > m:
            m = db
        if m > max_delta:
            max_delta = m
        if m > pixel_tolerance:
            bad_pixels += 1

    mae = sum_abs / total_channels
    mse = sum_sq / total_channels
    rmse = math.sqrt(mse)
    psnr_db = float("inf") if mse == 0 else 20.0 * math.log10(255.0 / rmse)
    return ImageMetrics(
        mae=round(mae, 4),
        rmse=round(rmse, 4),
        psnr_db=round(psnr_db, 2) if math.isfinite(psnr_db) else 999.0,
        max_delta=max_delta,
        bad_pixel_ratio=round(bad_pixels / total_pixels, 6),
        bad_pixel_count=bad_pixels,
        total_pixels=total_pixels,
        pixel_tolerance=pixel_tolerance,
    )


def save_diff_bmp(oracle: BmpImage, actual: BmpImage, path: Path) -> None:
    """Save side-by-side (oracle | actual | 4x amplified abs diff) as 24-bit BMP."""
    w, h = oracle.width, oracle.height
    out_w = w * 3
    stride = (out_w * 3 + 3) & ~3
    size = stride * h
    header = struct.pack(
        "<2sIHHI IIIHHIIIIII",
        b"BM", 54 + size, 0, 0, 54,
        40, out_w, h, 1, 24, 0, size, 0, 0, 0, 0,
    )
    buf = bytearray(header)
    buf.extend(b"\x00" * size)
    op, ap = oracle.pixels, actual.pixels
    for y in range(h):
        dst_y = h - 1 - y
        row_off = 54 + dst_y * stride
        for x in range(w):
            si = (y * w + x) * 3
            # oracle
            di = row_off + x * 3
            buf[di], buf[di + 1], buf[di + 2] = op[si + 2], op[si + 1], op[si]
            # actual
            di = row_off + (x + w) * 3
            buf[di], buf[di + 1], buf[di + 2] = ap[si + 2], ap[si + 1], ap[si]
            # 4x diff
            dr = min(255, abs(op[si] - ap[si]) * 4)
            dg = min(255, abs(op[si + 1] - ap[si + 1]) * 4)
            db = min(255, abs(op[si + 2] - ap[si + 2]) * 4)
            di = row_off + (x + w * 2) * 3
            buf[di], buf[di + 1], buf[di + 2] = db, dg, dr
    path.write_bytes(buf)


def find_blitz3d_home() -> Optional[Path]:
    raw = os.environ.get("BLITZ3D_HOME")
    if not raw:
        return None
    p = Path(raw)
    if (p / "bin" / "blitzcc.exe").is_file():
        return p
    return None


def ensure_blitzcs_ready(renderer: str, rebuild: bool) -> tuple[Path, Path]:
    cli_dll = REPO_ROOT / "src" / "BlitzCS.CLI" / "bin" / "Release" / "net10.0" / "BlitzCS.CLI.dll"
    if rebuild or not cli_dll.is_file():
        subprocess.run(
            ["dotnet", "build", str(REPO_ROOT / "src" / "BlitzCS.CLI"), "-c", "Release", "--nologo"],
            check=True,
        )

    if renderer == "d3d11":
        cat_dir = REPO_ROOT / "artifacts" / "windows-runtime-catalog"
        cat_path = cat_dir / "Win64.json"
        if rebuild or not cat_path.is_file():
            subprocess.run(
                ["dotnet", "build", str(REPO_ROOT / "tools" / "GenerateWindowsRuntimeCatalog"), "-c", "Release", "--nologo"],
                check=True,
            )
            subprocess.run(
                [
                    "dotnet", "run", "--project", str(REPO_ROOT / "tools" / "GenerateWindowsRuntimeCatalog"),
                    "-c", "Release", "--no-build", "--",
                    str(cat_dir), str(REPO_ROOT / "artifacts" / "native"),
                ],
                check=True,
            )
        return cli_dll, cat_path

    if renderer == "vulkan":
        cat_dir = REPO_ROOT / "artifacts" / "vulkan-runtime-catalog"
        cat_path = cat_dir / "Win64.json"
        gen_proj = REPO_ROOT / "tools" / "GenerateVulkanRuntimeCatalog"
        if rebuild or not cat_path.is_file():
            if not gen_proj.is_dir():
                raise FileNotFoundError(
                    f"Vulkan catalog generator not found at {gen_proj}; generate {cat_path} first."
                )
            subprocess.run(
                ["dotnet", "build", str(gen_proj), "-c", "Release", "--nologo"],
                check=True,
            )
            subprocess.run(
                [
                    "dotnet", "run", "--project", str(gen_proj),
                    "-c", "Release", "--no-build", "--",
                    str(cat_dir), str(REPO_ROOT / "artifacts" / "native"),
                ],
                check=True,
            )
        return cli_dll, cat_path

    raise ValueError(f"Unsupported renderer: {renderer}")


def run_oracle_scene(blitz3d_home: Path, scene_path: Path, work_dir: Path, timeout: int) -> tuple[Path, float]:
    t0 = time.perf_counter()
    env = os.environ.copy()
    env["blitzpath"] = str(blitz3d_home)
    exe_path = work_dir / f"{scene_path.stem}.exe"
    blitzcc = blitz3d_home / "bin" / "blitzcc.exe"
    comp = subprocess.run(
        [str(blitzcc), "+q", "-o", str(exe_path), str(scene_path)],
        cwd=str(work_dir),
        env=env,
        capture_output=True,
        text=True,
        timeout=timeout,
    )
    if comp.returncode != 0:
        raise RuntimeError(f"blitzcc failed ({comp.returncode}): {comp.stdout.strip()} {comp.stderr.strip()}")
    run = subprocess.run(
        [str(exe_path)],
        cwd=str(work_dir),
        env=env,
        capture_output=True,
        text=True,
        timeout=timeout,
    )
    if run.returncode != 0:
        raise RuntimeError(f"oracle exe failed ({run.returncode}): {run.stdout.strip()} {run.stderr.strip()}")
    out_bmp = work_dir / OUT_BMP_NAME
    if not out_bmp.is_file():
        raise RuntimeError(f"oracle exe did not produce {OUT_BMP_NAME}")
    return out_bmp, (time.perf_counter() - t0) * 1000.0


def run_blitzcs_scene(cli_dll: Path, catalog: Path, scene_path: Path, work_dir: Path, timeout: int) -> tuple[Path, float]:
    t0 = time.perf_counter()
    env = os.environ.copy()
    env.setdefault("BLITZCS_DEBUG", "0")
    run = subprocess.run(
        [
            "dotnet", str(cli_dll), "run", str(scene_path),
            "--externals", str(catalog),
            "--target", "windows-x64",
        ],
        cwd=str(work_dir),
        env=env,
        capture_output=True,
        text=True,
        timeout=timeout,
    )
    if run.returncode != 0:
        raise RuntimeError(f"blitzcs run failed ({run.returncode}): {run.stdout.strip()} {run.stderr.strip()}")
    out_bmp = work_dir / OUT_BMP_NAME
    if not out_bmp.is_file():
        raise RuntimeError(f"blitzcs run did not produce {OUT_BMP_NAME}")
    return out_bmp, (time.perf_counter() - t0) * 1000.0


def load_manifest() -> dict:
    if MANIFEST_PATH.is_file():
        return json.loads(MANIFEST_PATH.read_text(encoding="utf-8"))
    return {
        "defaults": {
            "pixel_tolerance": 16,
            "psnr_min": 30.0,
            "bad_ratio_max": 0.03,
            "mae_max": 4.0,
        },
        "profiles": {},
        "scenes": {},
    }


def scene_thresholds(manifest: dict, scene_stem: str) -> tuple[str, int, float, float, Optional[float]]:
    defaults = manifest.get("defaults", {})
    profiles = manifest.get("profiles", {})
    entry = manifest.get("scenes", {}).get(scene_stem, {})
    profile_name = entry.get("profile")
    cfg = dict(defaults)
    if profile_name and profile_name in profiles:
        cfg.update(profiles[profile_name])
    cfg.update({k: v for k, v in entry.items() if k in ("pixel_tolerance", "psnr_min", "bad_ratio_max", "mae_max")})
    category = entry.get("category", "general")
    return (
        category,
        int(cfg.get("pixel_tolerance", 16)),
        float(cfg.get("psnr_min", 30.0)),
        float(cfg.get("bad_ratio_max", 0.03)),
        float(cfg["mae_max"]) if cfg.get("mae_max") is not None else None,
    )


def main() -> int:
    parser = argparse.ArgumentParser(description="Run BlitzCS vs Blitz3D V1.118 render parity suite.")
    parser.add_argument("--renderer", choices=("d3d11", "vulkan"), default="d3d11")
    parser.add_argument("--filter", default="*", help="Glob pattern matching scene filename stems.")
    parser.add_argument("--timeout", type=int, default=60, help="Per-scene timeout in seconds.")
    parser.add_argument("--rebuild", action="store_true", help="Force rebuild of CLI and runtime catalog.")
    parser.add_argument("--list", action="store_true", help="List matching scenes and exit.")
    parser.add_argument("--oracle-dir", type=Path, help="Read cached oracle BMPs (<stem>.bmp) from this directory.")
    parser.add_argument("--save-oracle", type=Path, help="Copy newly captured oracle BMPs into this directory.")
    parser.add_argument("--actual-dir", type=Path, help="Save captured BlitzCS BMPs (<stem>.bmp) into this directory.")
    parser.add_argument("--diff-dir", type=Path, help="Save BlitzCS and side-by-side diff BMPs for every scene.")
    parser.add_argument("--report", type=Path, help="Write JSON report to this path.")
    parser.add_argument("--keep-temp", action="store_true", help="Keep temporary work directory.")
    args = parser.parse_args()

    scenes = sorted(p for p in SCENES_DIR.glob("*.bb") if fnmatch.fnmatch(p.stem, args.filter))
    if args.list:
        for s in scenes:
            print(s.name)
        print(f"Total: {len(scenes)} scenes")
        return 0

    if not scenes:
        print(f"No scenes matched filter '{args.filter}' in {SCENES_DIR}", file=sys.stderr)
        return 2

    manifest = load_manifest()
    blitz3d_home = find_blitz3d_home()
    if blitz3d_home is None and args.oracle_dir is None:
        print(
            "SKIP: BLITZ3D_HOME is not set or blitzcc.exe not found, and --oracle-dir was not provided.",
            file=sys.stderr,
        )
        return 0

    if args.save_oracle:
        args.save_oracle.mkdir(parents=True, exist_ok=True)
    if args.actual_dir:
        args.actual_dir.mkdir(parents=True, exist_ok=True)
    if args.diff_dir:
        args.diff_dir.mkdir(parents=True, exist_ok=True)

    cli_dll, catalog = ensure_blitzcs_ready(args.renderer, args.rebuild)
    print(f"Renderer: {args.renderer} | Catalog: {catalog}")
    print(f"Oracle: {args.oracle_dir if args.oracle_dir else blitz3d_home} | Scenes: {len(scenes)}")

    results: list[SceneResult] = []
    temp_root = Path(tempfile.mkdtemp(prefix=f"blitzcs_parity_{args.renderer}_"))
    try:
        for idx, scene in enumerate(scenes, 1):
            category, tol, psnr_min, bad_max, mae_max = scene_thresholds(manifest, scene.stem)
            oracle_dir = temp_root / f"{scene.stem}_oracle"
            actual_dir = temp_root / f"{scene.stem}_actual"
            oracle_dir.mkdir()
            actual_dir.mkdir()
            oracle_ms = 0.0
            blitzcs_ms = 0.0
            try:
                cached_oracle = args.oracle_dir / f"{scene.stem}.bmp" if args.oracle_dir else None
                if cached_oracle and cached_oracle.is_file():
                    oracle_bmp = cached_oracle
                else:
                    if blitz3d_home is None:
                        results.append(SceneResult(scene.stem, category, "skip", "missing cached oracle BMP"))
                        print(f"[{idx:02d}/{len(scenes):02d}] SKIP {scene.stem}: missing cached oracle BMP")
                        continue
                    oracle_bmp, oracle_ms = run_oracle_scene(blitz3d_home, scene, oracle_dir, args.timeout)
                    if args.save_oracle:
                        shutil.copy2(oracle_bmp, args.save_oracle / f"{scene.stem}.bmp")

                actual_bmp, blitzcs_ms = run_blitzcs_scene(cli_dll, catalog, scene, actual_dir, args.timeout)
                oracle_img = read_bmp(oracle_bmp)
                actual_img = read_bmp(actual_bmp)
                metrics = compare_images(oracle_img, actual_img, tol)

                ok_psnr = metrics.psnr_db >= psnr_min
                ok_bad = metrics.bad_pixel_ratio <= bad_max
                ok_mae = mae_max is None or metrics.mae <= mae_max
                passed = ok_psnr and ok_bad and ok_mae
                reason = "ok" if passed else (
                    f"psnr={metrics.psnr_db:.2f}<{psnr_min:.1f}" if not ok_psnr else
                    f"bad={metrics.bad_pixel_ratio*100:.2f}%>{bad_max*100:.2f}%" if not ok_bad else
                    f"mae={metrics.mae:.3f}>{mae_max:.3f}"
                )
                status = "pass" if passed else "fail"
                results.append(SceneResult(
                    name=scene.stem,
                    category=category,
                    status=status,
                    reason=reason,
                    oracle_ms=round(oracle_ms, 1),
                    blitzcs_ms=round(blitzcs_ms, 1),
                    metrics=metrics,
                    psnr_min=psnr_min,
                    bad_ratio_max=bad_max,
                    mae_max=mae_max,
                ))
                tag = "PASS" if passed else "FAIL"
                print(
                    f"[{idx:02d}/{len(scenes):02d}] {tag} {scene.stem:<42} "
                    f"PSNR={metrics.psnr_db:6.2f}dB MAE={metrics.mae:6.3f} "
                    f"max={metrics.max_delta:3d} bad={metrics.bad_pixel_ratio*100:5.2f}%"
                    + ("" if passed else f"  ({reason})")
                )
                if args.actual_dir:
                    shutil.copy2(actual_bmp, args.actual_dir / f"{scene.stem}.bmp")
                elif args.diff_dir:
                    shutil.copy2(actual_bmp, args.diff_dir / f"{scene.stem}_actual.bmp")
                if args.diff_dir:
                    save_diff_bmp(oracle_img, actual_img, args.diff_dir / f"{scene.stem}_diff.bmp")
            except Exception as exc:
                results.append(SceneResult(scene.stem, category, "error", str(exc), oracle_ms, blitzcs_ms))
                print(f"[{idx:02d}/{len(scenes):02d}] ERR  {scene.stem:<42} {exc}")
    finally:
        if args.keep_temp:
            print(f"Kept temp dir: {temp_root}")
        else:
            shutil.rmtree(temp_root, ignore_errors=True)

    passed_n = sum(1 for r in results if r.status == "pass")
    failed_n = sum(1 for r in results if r.status == "fail")
    error_n = sum(1 for r in results if r.status == "error")
    skipped_n = sum(1 for r in results if r.status == "skip")
    print(f"\nSummary ({args.renderer}): {passed_n} passed, {failed_n} failed, {error_n} errors, {skipped_n} skipped / {len(results)} total")

    if args.report:
        args.report.parent.mkdir(parents=True, exist_ok=True)
        payload = {
            "renderer": args.renderer,
            "total": len(results),
            "passed": passed_n,
            "failed": failed_n,
            "errors": error_n,
            "skipped": skipped_n,
            "results": [asdict(r) for r in results],
        }
        args.report.write_text(json.dumps(payload, indent=2), encoding="utf-8")
        print(f"Report written: {args.report}")

    return 0 if (failed_n == 0 and error_n == 0) else 1


if __name__ == "__main__":
    sys.exit(main())
