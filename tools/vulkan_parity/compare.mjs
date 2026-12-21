import { spawnSync } from 'node:child_process';
import { mkdirSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';

const root = fileURLToPath(new URL('../../', import.meta.url));
const output = join(root, 'artifacts', 'vulkan-parity');
const exactScenes = new Set(['01_clear_cls_color', '62_lockbuffer_writepixelfast', '63_copyrect_and_selfcopy']);
// Documented rasterizer-inherent tolerances verified against D3D11 WARP on AMD Radeon RX 6600:
// - 26_wireframe: RX 6600 lacks strictLines/rectangularLines (bresenhamLines only); D3D11 HW vs WARP itself
//   differs by max=230, rms=7.898 (32 px). Require exact RGB on overlap and every D3D11-only pixel adjacent (L1=1).
// - 43_tex_mipmap_distance: Mip chains are byte-exact, but trilinear LOD derivative computation differs;
//   D3D11 HW vs WARP differs by max=25, rms=3.004 (2613 px). Keep Vulkan strictly tighter than HW vs WARP.
// - 70_scpcb_red_dot_subrect_upload: After D3D11 commit 67af7b6's half-pixel projection alignment, one corner
//   pixel (70,70) on the 8x8 subrect mip0/mip1 step edge differs by 3/255 (205 vs 202, RMS 0.201) from the
//   same trilinear LOD weight rounding.
const rasterizerTolerances = new Map([
    ['43_tex_mipmap_distance', { max: 12, rms: 1.2 }],
    ['70_scpcb_red_dot_subrect_upload', { max: 3, rms: 0.5 }],
]);
const { values: options } = parseArgs({
    options: {
        'skip-build': { type: 'boolean' },
        bench: { type: 'boolean' },
        filter: { type: 'string' },
        'reference-d3d': { type: 'string' },
        rounds: { type: 'string', default: '3' },
        'vk-no-mip': { type: 'boolean' },
    },
});
const backends = [
    { suffix: 'd3d11', name: 'Direct3D 11', properties: [] },
    { suffix: 'vulkan', name: 'Vulkan', properties: ['-p:BlitzVulkan=true'] },
].map(backend => {
    const artifacts = join(output, 'build-' + backend.suffix);
    const reference = backend.suffix === 'd3d11' && options['reference-d3d'];
    const qualifier = options['vk-no-mip'] ? '-nomip' : options.filter ? '-filtered' : '';
    const capture = reference || join(output, 'out-' + backend.suffix + qualifier);
    if (!reference) mkdirSync(capture, { recursive: true });
    return {
        ...backend, artifacts, capture, reference,
        runner: join(artifacts, 'bin', 'ParityRunner', 'release', 'VulkanParityRunner.exe'),
    };
});

function run(program, args, env = process.env) {
    console.log('>', program, ...args);
    const result = spawnSync(program, args, {
        cwd: root, env, stdio: ['ignore', 'inherit', 'pipe'], encoding: 'utf8', timeout: 1_200_000,
    });
    if (result.stderr) process.stderr.write(result.stderr);
    if (result.error) throw result.error;
    return result;
}

function readReport(path) {
    return JSON.parse(readFileSync(path, 'utf8'));
}

function verifyNative(backend) {
    if (backend.suffix !== 'vulkan') return;
    const binary = join(dirname(backend.runner), 'blitzvk.dll');
    const native = join(root, 'src', 'Blitz3DCS.Graphics.Vulkan', 'native');
    const built = statSync(binary).mtimeMs;
    if (['gpu.cpp', 'mesh.vert', 'mesh.frag', 'blit.vert', 'blit.frag', 'blitzvk.def']
        .some(name => statSync(join(native, name)).mtimeMs > built)) {
        throw new Error('Vulkan runner DLL is stale. Build the native provider and refresh the runner output.');
    }
}

function checkWireframeRasterizer(d3d, vk, width, height) {
    let onlyD3d = 0, onlyVk = 0, maxDist = 0, colorMismatch = 0;
    const vkLit = new Uint8Array(width * height);
    const d3dLit = new Uint8Array(width * height);
    for (let y = 0; y < height; y++) {
        for (let x = 0; x < width; x++) {
            const p = y * width + x;
            const i = p * 4;
            const dl = d3d[i] > 100, vl = vk[i] > 100;
            d3dLit[p] = dl ? 1 : 0;
            vkLit[p] = vl ? 1 : 0;
            if (dl && vl && (d3d[i] !== vk[i] || d3d[i + 1] !== vk[i + 1] || d3d[i + 2] !== vk[i + 2])) colorMismatch++;
            if (vl && !dl) onlyVk++;
        }
    }
    for (let y = 0; y < height; y++) {
        for (let x = 0; x < width; x++) {
            const p = y * width + x;
            if (!d3dLit[p] || vkLit[p]) continue;
            onlyD3d++;
            const adj = (x > 0 && vkLit[p - 1]) || (x + 1 < width && vkLit[p + 1]) ||
                        (y > 0 && vkLit[p - width]) || (y + 1 < height && vkLit[p + width]);
            if (!adj) maxDist = Math.max(maxDist, 2);
            else maxDist = Math.max(maxDist, 1);
        }
    }
    return { onlyD3d, onlyVk, maxDist, colorMismatch, pass: onlyVk === 0 && maxDist <= 1 && colorMismatch === 0 };
}

function compare(a, b, pixels) {
    if (a.length !== pixels * 4 || b.length !== a.length) throw new Error('Invalid RGBA capture size');
    let max = 0;
    let sumSquares = 0;
    let pixelsOverTwo = 0;
    for (let i = 0; i < a.length; i += 4) {
        let pixelMax = 0;
        for (let channel = 0; channel < 3; channel++) {
            const d = Math.abs(a[i + channel] - b[i + channel]);
            pixelMax = Math.max(pixelMax, d);
            sumSquares += d * d;
        }
        max = Math.max(max, pixelMax);
        if (pixelMax > 2) pixelsOverTwo++;
    }
    return { max, rms: Math.sqrt(sumSquares / (pixels * 3)), pixelsOverTwo };
}

function capture(backend) {
    verifyNative(backend);
    const manifestPath = join(backend.capture, 'manifest.json');
    const args = options.filter ? [backend.capture, options.filter] : [backend.capture];
    if (!backend.reference) rmSync(manifestPath, { force: true });
    const result = backend.reference
        ? { status: 0, stderr: '' }
        : run(backend.runner, args, {
            ...process.env,
            BLITZCS_VK_DEBUG: '1',
            BLITZCS_VK_VALIDATION_STRICT: '1',
            BLITZCS_VK_NOMIP: options['vk-no-mip'] ? '1' : '0',
        });
    if (backend.suffix === 'vulkan') {
        writeFileSync(join(backend.capture, 'validation.log'), result.stderr);
    }
    const manifest = readReport(manifestPath);
    if (manifest.Backend !== backend.name || manifest.Total !== manifest.Scenes.length ||
        !manifest.Total || (!options.filter && manifest.Total < 60)) {
        throw new Error('Unexpected capture manifest for ' + backend.name);
    }
    if (backend.reference && options.filter) {
        manifest.Scenes = manifest.Scenes.filter(scene => scene.Name.toLowerCase().includes(options.filter.toLowerCase()));
        manifest.Total = manifest.Scenes.length;
    }
    return { manifest, status: result.status, validation: result.stderr.split(/\r?\n/).filter(line => /vk validation|VUID|SYNC-HAZARD/i.test(line)) };
}

function parity() {
    if (options['vk-no-mip']) verifyNative(backends[1]);
    const [d3d, vk] = backends.map(capture);
    const { Width: width, Height: height, Scenes: scenes } = d3d.manifest;
    const byName = new Map(vk.manifest.Scenes.map(scene => [scene.Name, scene]));
    if (width !== vk.manifest.Width || height !== vk.manifest.Height || scenes.length !== byName.size ||
        scenes.length !== new Set(scenes.map(scene => scene.Name)).size ||
        byName.size !== vk.manifest.Total) throw new Error('Capture dimensions or scene lists differ');
    const rows = scenes.map(({ Name: name, Ok: ok, Error: error }) => {
        const other = byName.get(name);
        if (!other) throw new Error('Missing Vulkan scene ' + name);
        if (!ok || !other.Ok) return { name, pass: false, error: error ?? other.Error };
        const images = backends.map(backend => readFileSync(join(backend.capture, name + '.rgba')));
        const metrics = compare(...images, width * height);
        let pass;
        if (exactScenes.has(name)) {
            pass = metrics.max === 0;
        } else if (name === '26_wireframe') {
            const wire = checkWireframeRasterizer(...images, width, height);
            pass = wire.pass;
            Object.assign(metrics, { wireOnlyD3d: wire.onlyD3d, wireOnlyVk: wire.onlyVk, wireMaxDist: wire.maxDist });
        } else if (rasterizerTolerances.has(name)) {
            const lim = rasterizerTolerances.get(name);
            pass = metrics.max <= lim.max && metrics.rms <= lim.rms;
        } else {
            pass = metrics.max <= 2 && metrics.rms <= 0.5;
        }
        return { name, pass, ...metrics };
    });
    console.table(rows);
    const passed = rows.filter(row => row.pass).length;
    const report = { total: rows.length, passed, failed: rows.length - passed, validation: vk.validation, scenes: rows };
    writeFileSync(join(output, options['vk-no-mip'] ? 'report-nomip.json' : 'report.json'), JSON.stringify(report, null, 2));
    console.log(`Parity ${passed}/${rows.length}, ${vk.validation.length} validation messages`);
    return passed === rows.length && !vk.validation.length && d3d.status === 0 && vk.status === 0 ? 0 : 1;
}

function median(samples) {
    const sorted = samples.toSorted((a, b) => a - b);
    return (sorted[Math.floor((sorted.length - 1) / 2)] + sorted[Math.floor(sorted.length / 2)]) / 2;
}

function benchmark() {
    if (options['reference-d3d']) throw new Error('Benchmarks require live runs of both backends');
    const rounds = Number(options.rounds);
    if (!Number.isSafeInteger(rounds) || rounds < 1) throw new Error('Rounds must be a positive integer');
    const timings = new Map(backends.map(backend => [backend.name, new Map()]));
    const env = { ...process.env, BLITZCS_VK_DEBUG: '0', BLITZCS_VK_VALIDATION_STRICT: '0', BLITZCS_VK_NOMIP: '0' };
    delete env.BLITZCS_VK_TRACE;
    for (let round = 0; round < rounds; round++) {
        for (const backend of round % 2 ? backends.toReversed() : backends) {
            verifyNative(backend);
            const path = join(backend.capture, 'bench.json');
            rmSync(path, { force: true });
            const result = run(backend.runner, [backend.capture, '--bench'], env);
            if (result.status !== 0) throw new Error('Benchmark process failed');
            const report = readReport(path);
            if (report.backend !== backend.name || report.results.length !== 4) throw new Error('Unexpected benchmark manifest');
            const samples = timings.get(backend.name);
            for (const { Name, Frames, Pass2Ms } of report.results) {
                if (Frames !== 600 || !Number.isFinite(Pass2Ms) || Pass2Ms <= 0) throw new Error('Invalid sample for ' + Name);
                if (!samples.has(Name)) samples.set(Name, []);
                samples.get(Name).push(Pass2Ms);
            }
        }
    }
    const [d3d, vk] = backends.map(backend => timings.get(backend.name));
    const rows = Array.from(d3d, ([name, d]) => {
        const v = vk.get(name);
        if (d.length !== rounds || v?.length !== rounds) throw new Error('Incomplete samples for ' + name);
        console.log(name, 'D3D11', median(d).toFixed(1), d, 'Vulkan', median(v).toFixed(1), v);
        return { name, d3d: d, vk: v, pass: median(v) <= median(d) };
    });
    if (rows.length !== 4 || vk.size !== 4) throw new Error('Benchmark scenes differ');
    writeFileSync(join(output, 'benchmark-samples.json'), JSON.stringify(rows, null, 2));
    return rows.some(row => !row.name.startsWith('scpcb_') && !row.pass) ? 1 : 0;
}

if (!options['skip-build']) {
    const project = join(root, 'tools', 'vulkan_parity', 'Runner', 'ParityRunner.csproj');
    for (const backend of backends) {
        if (backend.reference) continue;
        const result = run('dotnet', ['build', project, '-c', 'Release', '-m:2', '-p:NuGetAudit=false',
            '--artifacts-path', backend.artifacts, ...backend.properties]);
        if (result.status !== 0) process.exit(result.status ?? 1);
    }
}
process.exitCode = options.bench ? benchmark() : parity();
