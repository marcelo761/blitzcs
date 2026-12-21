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

function buildArgs(kind, file, opts, baseDir) {
  const options = opts || {};
  const target = String(options.target || "auto").toLowerCase();
  const layout = String(options.layout || "singleFile").toLowerCase();
  const subsystem = String(options.subsystem || "console").toLowerCase();
  const renderer = String(options.renderer || "d3d11").toLowerCase();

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
