using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Blitz3DCS.Audio;
using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Blitz3DCS.Runtime;
using BlitzCS.Compiler;
using BlitzCS.LegacyRuntime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

var minutes = 20;
string? reportPath = null;
var skipGraphics = false;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--minutes" && i + 1 < args.Length) minutes = int.Parse(args[++i]);
    else if (args[i] == "--report" && i + 1 < args.Length) reportPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--no-graphics") skipGraphics = true;
}

if (minutes < 1) throw new ArgumentOutOfRangeException(nameof(minutes));

var tempDir = Path.Combine(Path.GetTempPath(), $"blitzcs_soak_{Guid.NewGuid():N}");
Directory.CreateDirectory(tempDir);
var wavPath = Path.Combine(tempDir, "soak.wav");
File.WriteAllBytes(wavPath, CreateSilentWav());
var filePath = Path.Combine(tempDir, "io.dat");
var dirPath = Path.Combine(tempDir, "sub");
var zipPath = Path.Combine(tempDir, "soak.zip");
var copyPath = Path.Combine(tempDir, "copy.dat");

var infoBank = LegacyBanks.CreateBank(80);
var dataBank = LegacyBanks.CreateBank(1024);
var outBank = LegacyBanks.CreateBank(1024);
for (var i = 0; i < 1024; i++) LegacyBanks.PokeByte(dataBank, i, i & 0xff);

// Compile a real BlitzCS Type churn program once into a live collectible assembly.
var typeChurn = CompileTypeChurn();

Fmod375.FSOUND_Close();
Fmod375.FSOUND_SetOutput(0); // FSOUND_OUTPUT_NOSOUND
if (Fmod375.FSOUND_Init(44100, 64, 0) == 0)
    throw new InvalidOperationException("Failed to initialize FMOD NOSOUND driver for soak test.");

var tcpPort = FindFreePort();
LegacyStreams.TCPTimeouts(500, 500);

var useGraphics = !skipGraphics && OperatingSystem.IsWindows();
var modeSwitches = 0;
var camera = 0;
var cube = 0;
void OpenGraphics(int w, int h)
{
    if (!useGraphics) return;
    LegacyGraphics.Graphics3D(w, h, 0, 2);
    if (camera == 0)
    {
        camera = LegacyGraphics.CreateCamera();
        cube = LegacyGraphics.CreateCube();
        LegacyScene.PositionEntity(cube, 0, 0, 5);
    }
    modeSwitches++;
}

var samples = new List<SoakSample>();
long iterations = 0;
var started = Stopwatch.StartNew();
var totalDuration = TimeSpan.FromMinutes(minutes);

Console.WriteLine($"BlitzCS runtime soak starting: duration={minutes}m, graphics={useGraphics}, temp={tempDir}");
Console.WriteLine("minute,elapsed_s,iterations,switches,managed_mb,committed_mb,private_mb,workingset_mb,handles");

try
{
    OpenGraphics(320, 240);

    // Warmup cycle so JIT, driver caches, and pools reach steady state before baseline.
    for (var w = 0; w < 5; w++)
    {
        RunIteration(w);
        iterations++;
    }
    if (useGraphics)
    {
        LegacyGraphics.EndGraphics();
        OpenGraphics(320, 240);
    }

    var baseline = CaptureSample(0, started.Elapsed.TotalSeconds, iterations, modeSwitches);
    samples.Add(baseline);
    PrintSample(baseline);

    var nextSampleMinute = 1;
    var iter = 0;
    while (started.Elapsed < totalDuration)
    {
        RunIteration(iter++);
        iterations++;

        // Pace slightly so we don't starve sibling agents while still exercising thousands of cycles.
        Thread.Sleep(50);

        if (started.Elapsed >= TimeSpan.FromMinutes(nextSampleMinute) || started.Elapsed >= totalDuration)
        {
            if (useGraphics)
            {
                var (w, h) = (nextSampleMinute % 2 == 0) ? (320, 240) : (480, 360);
                LegacyGraphics.EndGraphics();
                OpenGraphics(w, h);
            }
            var sample = CaptureSample(nextSampleMinute, started.Elapsed.TotalSeconds, iterations, modeSwitches);
            samples.Add(sample);
            PrintSample(sample);
            nextSampleMinute++;
        }
    }

    // Compare warmed-up steady state (sample 1 when available, else sample 0) to final sample.
    var reference = samples.Count > 2 ? samples[1] : samples[0];
    var final = samples[^1];
    var dManagedMb = (final.ManagedBytes - reference.ManagedBytes) / (1024.0 * 1024.0);
    var dPrivateMb = (final.PrivateBytes - reference.PrivateBytes) / (1024.0 * 1024.0);
    var dHandles = final.Handles - reference.Handles;

    Console.WriteLine($"Summary (min {reference.Minute} -> min {final.Minute}): " +
                      $"dManaged={dManagedMb:F2} MiB, dPrivate={dPrivateMb:F2} MiB, dHandles={dHandles}");

    var passed = dManagedMb < 24.0 && dPrivateMb < 80.0 && dHandles <= 64;
    if (reportPath is not null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        var report = new
        {
            minutes,
            graphics = useGraphics,
            totalIterations = iterations,
            modeSwitches,
            passed,
            referenceMinute = reference.Minute,
            finalMinute = final.Minute,
            deltaManagedMiB = Math.Round(dManagedMb, 3),
            deltaPrivateMiB = Math.Round(dPrivateMb, 3),
            deltaHandles = dHandles,
            samples
        };
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        Console.WriteLine($"Report written to {reportPath}");
    }

    return passed ? 0 : 1;
}
finally
{
    if (useGraphics)
    {
        try { LegacyGraphics.EndGraphics(); } catch { }
    }
    Fmod375.FSOUND_Close();
    LegacyBanks.FreeBank(infoBank);
    LegacyBanks.FreeBank(dataBank);
    LegacyBanks.FreeBank(outBank);
    try { Directory.Delete(tempDir, recursive: true); } catch { }
}

void RunIteration(int n)
{
    // 1. Banks
    var b1 = LegacyBanks.CreateBank(4096);
    LegacyBanks.PokeInt(b1, 0, n);
    LegacyBanks.ResizeBank(b1, 8192);
    LegacyBanks.CopyBank(b1, 0, b1, 1024, 256);
    _ = LegacyBanks.PeekInt(b1, 1024);
    LegacyBanks.FreeBank(b1);

    // 2. Strings (including >64 KiB)
    var big = LegacyStrings.String("AbCdEfGh", 8192);
    _ = LegacyStrings.Replace(LegacyStrings.Upper(big), "ABCD", "1234");
    _ = LegacyStrings.Trim("  \t" + LegacyStrings.Chr(160) + "soak" + LegacyStrings.Chr(9));

    // 3. Files & streams & CopyStream
    var wf = LegacyStreams.WriteFile(filePath);
    LegacyStreams.WriteInt(wf, n);
    LegacyStreams.WriteLine(wf, "soak-line");
    LegacyStreams.WriteBytes(dataBank, wf, 0, 512);
    LegacyStreams.CloseFile(wf);

    var rf = LegacyStreams.ReadFile(filePath);
    var cf = LegacyStreams.WriteFile(copyPath);
    LegacyStreams.CopyStream(rf, cf, 256);
    LegacyStreams.CloseFile(rf);
    LegacyStreams.CloseFile(cf);
    LegacyStreams.DeleteFile(copyPath);

    // 4. Directories
    LegacyStreams.CreateDir(dirPath);
    var d = LegacyStreams.ReadDir(dirPath);
    while (LegacyStreams.NextFile(d).Length != 0) { }
    LegacyStreams.CloseDir(d);
    LegacyStreams.DeleteDir(dirPath);

    // 5. Timers
    var t = LegacyTimers.CreateTimer(60);
    LegacyTimers.FreeTimer(t);

    // 6. ZIP write + read (every 5th iteration)
    if (n % 5 == 0)
    {
        var zw = LegacyZip.ZlibWapi_ZipOpen(zipPath, 0);
        if (zw != 0)
        {
            LegacyZip.ZlibWapi_ZipOpenNewFileInZip(zw, "data.bin", infoBank, 0, 0, 0, 0, "soak", 8, 1);
            LegacyZip.ZlibWapi_ZipWriteFileInZip(zw, dataBank, 1024);
            LegacyZip.ZlibWapi_ZipCloseFileInZip(zw);
            LegacyZip.ZlibWapi_ZipClose(zw, "ok");
        }
        var zr = LegacyZip.ZlibWapi_UnzOpen(zipPath);
        if (zr != 0)
        {
            LegacyZip.ZlibWapi_UnzGoToFirstFile(zr);
            LegacyZip.ZlibWapi_UnzOpenCurrentFile(zr);
            LegacyZip.ZlibWapi_UnzReadCurrentFile(zr, outBank, 1024);
            LegacyZip.ZlibWapi_UnzCloseCurrentFile(zr);
            LegacyZip.ZlibWapi_UnzClose(zr);
        }
    }

    // 7. TCP & UDP loopback (every 5th iteration)
    if (n % 5 == 0)
    {
        var srv = LegacyStreams.CreateTCPServer(tcpPort);
        if (srv != 0)
        {
            var cli = LegacyStreams.OpenTCPStream("127.0.0.1", tcpPort);
            var acc = LegacyStreams.AcceptTCPStream(srv);
            if (cli != 0 && acc != 0)
            {
                LegacyStreams.WriteInt(cli, n);
                _ = LegacyStreams.ReadInt(acc);
            }
            if (cli != 0) LegacyStreams.CloseTCPStream(cli);
            if (acc != 0) LegacyStreams.CloseTCPStream(acc);
            LegacyStreams.CloseTCPServer(srv);
        }

        var ua = LegacyStreams.CreateUDPStream(0);
        var ub = LegacyStreams.CreateUDPStream(0);
        if (ua != 0 && ub != 0)
        {
            LegacyStreams.WriteInt(ua, n);
            LegacyStreams.SendUDPMsg(ua, 0x7f000001, LegacyStreams.UDPStreamPort(ub));
            LegacyStreams.UDPTimeouts(200);
            if (LegacyStreams.RecvUDPMsg(ub) != 0) _ = LegacyStreams.ReadInt(ub);
        }
        LegacyStreams.CloseUDPStream(ua);
        LegacyStreams.CloseUDPStream(ub);
    }

    // 8. Real BlitzCS Type New/Delete churn
    typeChurn();

    // 9. Audio (every 2nd iteration)
    if (n % 2 == 0)
    {
        var snd = NativeAudio.LoadSound(wavPath);
        if (snd != 0)
        {
            var ch = NativeAudio.PlaySound(snd);
            if (ch != 0)
            {
                NativeAudio.ChannelVolume(ch, 0.25f);
                NativeAudio.StopChannel(ch);
            }
            NativeAudio.FreeSound(snd);
        }
    }

    // 10. Graphics & scene entities
    if (useGraphics)
    {
        var pivot = LegacyScene.CreatePivot();
        var light = LegacyGraphics.CreateLight();
        var sprite = LegacyGraphics.CreateSprite();
        var mesh = LegacyGraphics.CreateMesh();
        var surf = LegacyGraphics.CreateSurface(mesh);
        var v0 = LegacyGraphics.AddVertex(surf, 0, 0, 0);
        var v1 = LegacyGraphics.AddVertex(surf, 1, 0, 0);
        var v2 = LegacyGraphics.AddVertex(surf, 0, 1, 0);
        LegacyGraphics.AddTriangle(surf, v0, v1, v2);
        var tex = LegacyGraphics.CreateTexture(64, 64);
        var img = LegacyGraphics.CreateImage(64, 64);
        var brush = LegacyGraphics.CreateBrush(128, 200, 255);
        LegacyGraphics.BrushTexture(brush, tex);
        LegacyGraphics.PaintEntity(mesh, brush);

        LegacyGraphics.Cls();
        LegacyGraphics.RenderWorld();
        LegacyGraphics.Flip(0);

        LegacyGraphics.FreeBrush(brush);
        LegacyGraphics.FreeImage(img);
        LegacyGraphics.FreeTexture(tex);
        LegacyGraphics.FreeEntity(mesh);
        LegacyGraphics.FreeEntity(sprite);
        LegacyGraphics.FreeEntity(light);
        LegacyGraphics.FreeEntity(pivot);

        if (n % 10 == 0)
        {
            var font = LegacyGraphics.LoadFont("Arial", 14);
            if (font != 0) LegacyGraphics.FreeFont(font);
        }
    }
}

static SoakSample CaptureSample(int minute, double elapsedSeconds, long iterations, int switches)
{
    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    GC.WaitForPendingFinalizers();
    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    var gcInfo = GC.GetGCMemoryInfo();
    using var proc = Process.GetCurrentProcess();
    proc.Refresh();
    return new(minute, Math.Round(elapsedSeconds, 1), iterations, switches,
        GC.GetTotalMemory(true), gcInfo.TotalCommittedBytes,
        proc.PrivateMemorySize64, proc.WorkingSet64, proc.HandleCount);
}

static void PrintSample(SoakSample s) =>
    Console.WriteLine($"{s.Minute},{s.ElapsedSeconds:F1},{s.Iterations},{s.ModeSwitches}," +
                      $"{s.ManagedBytes / (1024.0 * 1024.0):F2},{s.GcCommittedBytes / (1024.0 * 1024.0):F2}," +
                      $"{s.PrivateBytes / (1024.0 * 1024.0):F2},{s.WorkingSetBytes / (1024.0 * 1024.0):F2},{s.Handles}");

static int FindFreePort()
{
    using var l = new TcpListener(IPAddress.Loopback, 0);
    l.Start();
    return ((IPEndPoint)l.LocalEndpoint).Port;
}

static Action CompileTypeChurn()
{
    const string source = """
        Type Node
            Field id%
            Field label$
        End Type
        Function Churn()
            For i = 1 To 100
                Local n.Node = New Node
                n\id = i
                n\label = "item"
                Delete n
            Next
        End Function
        Churn()
        """;
    var code = BasicCompiler.Compile(source, "soak_types.bb");
    var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(path => MetadataReference.CreateFromFile(path));
    var compilation = CSharpCompilation.Create(
        "SoakTypes", [CSharpSyntaxTree.ParseText(code)], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    using var ms = new MemoryStream();
    var emit = compilation.Emit(ms);
    if (!emit.Success)
        throw new InvalidOperationException("Failed to emit Type churn snippet: " +
            string.Join("; ", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
    ms.Position = 0;
    var alc = new AssemblyLoadContext("SoakTypesAlc", isCollectible: false);
    var asm = alc.LoadFromStream(ms);
    var method = asm.GetType("GeneratedProgram")?.GetMethod("Churn", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
        ?? asm.GetTypes().SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .First(m => string.Equals(m.Name, "churn", StringComparison.OrdinalIgnoreCase) && m.GetParameters().Length == 0);
    if (method.ReturnType == typeof(void))
        return (Action)Delegate.CreateDelegate(typeof(Action), method);
    return () => { method.Invoke(null, null); };
}

static byte[] CreateSilentWav(int sampleRate = 8000, int samples = 800)
{
    var dataSize = samples * 2;
    using var ms = new MemoryStream(44 + dataSize);
    using var bw = new BinaryWriter(ms);
    bw.Write("RIFF"u8);
    bw.Write(36 + dataSize);
    bw.Write("WAVEfmt "u8);
    bw.Write(16);
    bw.Write((short)1);
    bw.Write((short)1);
    bw.Write(sampleRate);
    bw.Write(sampleRate * 2);
    bw.Write((short)2);
    bw.Write((short)16);
    bw.Write("data"u8);
    bw.Write(dataSize);
    bw.Write(new byte[dataSize]);
    return ms.ToArray();
}

sealed record SoakSample(
    int Minute,
    double ElapsedSeconds,
    long Iterations,
    int ModeSwitches,
    long ManagedBytes,
    long GcCommittedBytes,
    long PrivateBytes,
    long WorkingSetBytes,
    int Handles);
