const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");

const { findBundledManifest, buildArgs } = require("../commandArgs");

function createTempBase(t, { includeD3d11 = true, includeVulkan = true } = {}) {
  const baseDir = fs.mkdtempSync(path.join(os.tmpdir(), "blitzcs-command-args-"));
  t.after(() => fs.rmSync(baseDir, { recursive: true, force: true }));

  if (includeD3d11) {
    const dir = path.join(baseDir, "cli", "runtime");
    fs.mkdirSync(dir, { recursive: true });
    fs.writeFileSync(
      path.join(dir, "runtime.json"),
      JSON.stringify({ runtimeTargets: { Win32: "Win32.json", Win64: "Win64.json" } }),
      "utf8"
    );
  }

  if (includeVulkan) {
    const dir = path.join(baseDir, "cli", "runtime-vulkan");
    fs.mkdirSync(dir, { recursive: true });
    fs.writeFileSync(
      path.join(dir, "runtime.json"),
      JSON.stringify({ runtimeTargets: { Win64: "Win64.json" } }),
      "utf8"
    );
  }

  return baseDir;
}

test("auto passes no --target", (t) => {
  const baseDir = createTempBase(t);
  const file = "D:\\Games\\Main.bb";
  const manifest = path.join(baseDir, "cli", "runtime", "runtime.json");

  const result = buildArgs(
    "run",
    file,
    { target: "auto", layout: "singleFile", subsystem: "console", renderer: "d3d11" },
    baseDir
  );

  assert.deepEqual(result, {
    args: ["run", file, "--externals", manifest]
  });
});

test("win32 adds --target Win32", (t) => {
  const baseDir = createTempBase(t);
  const file = "D:\\Games\\Main.bb";
  const manifest = path.join(baseDir, "cli", "runtime", "runtime.json");

  const result = buildArgs(
    "run",
    file,
    { target: "win32", layout: "singleFile", subsystem: "console", renderer: "d3d11" },
    baseDir
  );

  assert.deepEqual(result, {
    args: ["run", file, "--externals", manifest, "--target", "Win32"]
  });
});

test("win64 adds --target Win64", (t) => {
  const baseDir = createTempBase(t);
  const file = "D:\\Games\\Main.bb";
  const manifest = path.join(baseDir, "cli", "runtime", "runtime.json");

  const result = buildArgs(
    "run",
    file,
    { target: "win64", layout: "singleFile", subsystem: "console", renderer: "d3d11" },
    baseDir
  );

  assert.deepEqual(result, {
    args: ["run", file, "--externals", manifest, "--target", "Win64"]
  });
});

test("build folder gui", (t) => {
  const baseDir = createTempBase(t);
  const file = "D:\\Games\\Main.bb";
  const manifest = path.join(baseDir, "cli", "runtime", "runtime.json");

  const result = buildArgs(
    "build",
    file,
    { target: "win64", layout: "folder", subsystem: "gui", renderer: "d3d11" },
    baseDir
  );

  assert.deepEqual(result, {
    args: ["build", file, "--externals", manifest, "--target", "Win64", "--folder", "--gui"]
  });
});

test("build singleFile console adds nothing", (t) => {
  const baseDir = createTempBase(t);
  const file = "D:\\Games\\Main.bb";
  const manifest = path.join(baseDir, "cli", "runtime", "runtime.json");

  const result = buildArgs(
    "build",
    file,
    { target: "auto", layout: "singleFile", subsystem: "console", renderer: "d3d11" },
    baseDir
  );

  assert.deepEqual(result, {
    args: ["build", file, "--externals", manifest]
  });
});

test("vulkan + win32 is an error for run, build, and check-semantics", (t) => {
  const baseDir = createTempBase(t);
  const file = "D:\\Games\\Main.bb";

  for (const kind of ["run", "build", "check-semantics"]) {
    const result = buildArgs(
      kind,
      file,
      { target: "win32", layout: "singleFile", subsystem: "console", renderer: "vulkan" },
      baseDir
    );

    assert.equal(typeof result.error, "string", `expected error for ${kind}`);
    assert.match(result.error, /Vulkan/);
    assert.match(result.error, /Win32/);
    assert.equal(result.args, undefined);
  }
});

test("unknown target, layout, subsystem, or renderer returns an error", (t) => {
  const baseDir = createTempBase(t);
  const file = "D:\\Games\\Main.bb";

  const cases = [
    [{ target: "win86" }, /target/i],
    [{ layout: "zip" }, /layout/i],
    [{ subsystem: "windowed" }, /subsystem/i],
    [{ renderer: "opengl" }, /renderer/i]
  ];

  for (const [override, pattern] of cases) {
    const result = buildArgs(
      "build",
      file,
      { target: "auto", layout: "singleFile", subsystem: "console", renderer: "d3d11", ...override },
      baseDir
    );

    assert.equal(typeof result.error, "string");
    assert.match(result.error, pattern);
    assert.equal(result.args, undefined);
  }
});

test("vulkan manifest falls back to d3d11 when missing", (t) => {
  const baseDirWithVulkan = createTempBase(t, { includeD3d11: true, includeVulkan: true });
  assert.equal(
    findBundledManifest("vulkan", baseDirWithVulkan),
    path.join(baseDirWithVulkan, "cli", "runtime-vulkan", "runtime.json")
  );

  const baseDirWithoutVulkan = createTempBase(t, { includeD3d11: true, includeVulkan: false });
  assert.equal(
    findBundledManifest("vulkan", baseDirWithoutVulkan),
    path.join(baseDirWithoutVulkan, "cli", "runtime", "runtime.json")
  );

  const emptyBaseDir = createTempBase(t, { includeD3d11: false, includeVulkan: false });
  assert.equal(findBundledManifest("vulkan", emptyBaseDir), null);
});
