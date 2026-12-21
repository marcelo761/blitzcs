const fs = require("fs");
const path = require("path");

function findBundledManifest(renderer, baseDir) {
  const normalizedRenderer = String(renderer || "d3d11").toLowerCase();
  if (normalizedRenderer === "vulkan") {
    const vulkanManifest = path.join(baseDir, "cli", "runtime-vulkan", "runtime.json");
    if (fs.existsSync(vulkanManifest)) return vulkanManifest;
  }
  const d3d11Manifest = path.join(baseDir, "cli", "runtime", "runtime.json");
  if (fs.existsSync(d3d11Manifest)) return d3d11Manifest;
  return null;
}

const ALLOWED_TARGETS = new Set(["auto", "win32", "win64"]);
const ALLOWED_LAYOUTS = new Set(["singlefile", "folder"]);
const ALLOWED_SUBSYSTEMS = new Set(["console", "gui"]);
const ALLOWED_RENDERERS = new Set(["d3d11", "vulkan"]);

function normalizeOption(value, fallback, allowed, name) {
  const raw = value === undefined || value === null ? fallback : value;
  const normalized = String(raw).toLowerCase();
  if (!allowed.has(normalized)) {
    const validList = Array.from(allowed).join(", ");
    return { error: `BlitzCS: Unknown ${name} '${raw}'. Valid values: ${validList}.` };
  }
  return { value: normalized };
}

function buildArgs(kind, file, opts, baseDir) {
  const options = opts || {};
  const targetRes = normalizeOption(options.target, "auto", ALLOWED_TARGETS, "target");
  if (targetRes.error) return { error: targetRes.error };
  const layoutRes = normalizeOption(options.layout, "singleFile", ALLOWED_LAYOUTS, "layout");
  if (layoutRes.error) return { error: layoutRes.error };
  const subsystemRes = normalizeOption(options.subsystem, "console", ALLOWED_SUBSYSTEMS, "subsystem");
  if (subsystemRes.error) return { error: subsystemRes.error };
  const rendererRes = normalizeOption(options.renderer, "d3d11", ALLOWED_RENDERERS, "renderer");
  if (rendererRes.error) return { error: rendererRes.error };

  const target = targetRes.value;
  const layout = layoutRes.value;
  const subsystem = subsystemRes.value;
  const renderer = rendererRes.value;

  if (renderer === "vulkan" && target === "win32") {
    return {
      error: "BlitzCS: Vulkan renderer is only available on Win64, not Win32. Change blitzcs.renderer to 'd3d11' or choose Win64/Auto."
    };
  }

  const args = [kind, file];
  const manifest = findBundledManifest(renderer, baseDir);
  if (manifest) args.push("--externals", manifest);

  if (target === "win32") args.push("--target", "Win32");
  else if (target === "win64") args.push("--target", "Win64");

  if (kind === "build") {
    if (layout === "folder") args.push("--folder");
    if (subsystem === "gui") args.push("--gui");
  }

  return { args };
}

module.exports = {
  findBundledManifest,
  buildArgs
};
