using System.Security.Cryptography;
using System.Text.Json;
using Blitz3DCS.Audio;

static string Arg(string[] args, string name, string? fallback = null)
{
    var index = Array.IndexOf(args, name);
    if (index < 0) return fallback ?? throw new ArgumentException($"Missing required option {name}.");
    if (index + 1 >= args.Length) throw new ArgumentException($"Missing value for {name}.");
    return args[index + 1];
}

static int WriteWave(string path)
{
    const int rate = 44100;
    const int seconds = 2;
    const short channels = 2;
    const short bits = 16;
    var frames = rate * seconds;
    using var file = File.Create(path);
    using var writer = new BinaryWriter(file);
    writer.Write("RIFF"u8); writer.Write(36 + frames * channels * sizeof(short)); writer.Write("WAVE"u8);
    writer.Write("fmt "u8); writer.Write(16); writer.Write((short)1); writer.Write(channels);
    writer.Write(rate); writer.Write(rate * channels * bits / 8); writer.Write((short)(channels * bits / 8)); writer.Write(bits);
    writer.Write("data"u8); writer.Write(frames * channels * sizeof(short));
    for (var i = 0; i < frames; i++)
    {
        var sample = (short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 12000);
        writer.Write(sample); writer.Write((short)-sample);
    }
    writer.Flush();
    return (int)file.Length;
}

static void Require(int result, string operation)
{
    if (result == 0) throw new InvalidOperationException($"{operation} failed: FSOUND_GetError()={Fmod375.FSOUND_GetError()}");
}

try
{
    var oggPath = Path.GetFullPath(Arg(args, "--ogg"));
    var workDir = Path.GetFullPath(Arg(args, "--work-dir", Path.Combine(AppContext.BaseDirectory, "audio-smoke")));
    var outputType = int.Parse(Arg(args, "--output", "0"));
    if (!File.Exists(oggPath) || !oggPath.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("--ogg must identify an existing OGG file.");

    Directory.CreateDirectory(workDir);
    var wavPath = Path.Combine(workDir, "generated-stereo.wav");
    var wavLength = WriteWave(wavPath);

    Require(Fmod375.FSOUND_SetOutput(outputType), "FSOUND_SetOutput");
    Require(Fmod375.FSOUND_Init(44100, 16, 0), "FSOUND_Init");

    const int FsoundFree = -1, FsoundLoopNormal = 2, Fsound2D = 0x2000;
    var sample = Fmod375.FSOUND_Sample_Load(FsoundFree, wavPath, Fsound2D, 0, 0);
    var stream = Fmod375.FSOUND_Stream_Open(oggPath, Fsound2D, 0, 0);
    if (sample == 0 || stream == 0)
        throw new InvalidOperationException($"Asset load failed: sample={sample}, stream={stream}, err={Fmod375.FSOUND_GetError()}");

    Require(Fmod375.FSOUND_Sample_SetMode(sample, FsoundLoopNormal), "FSOUND_Sample_SetMode");
    var channelA = Fmod375.FSOUND_PlaySound(FsoundFree, sample);
    var channelB = Fmod375.FSOUND_PlaySound(FsoundFree, sample);
    var streamChannel = Fmod375.FSOUND_Stream_Play(FsoundFree, stream);
    if (channelA < 0 || channelB < 0 || streamChannel < 0)
        throw new InvalidOperationException($"Playback setup failed: err={Fmod375.FSOUND_GetError()}");

    Require(Fmod375.FSOUND_SetVolume(channelA, 192), "FSOUND_SetVolume");
    Require(Fmod375.FSOUND_SetPan(channelA, 48), "FSOUND_SetPan");
    Require(Fmod375.FSOUND_SetFrequency(channelA, 48000), "FSOUND_SetFrequency");
    Require(Fmod375.FSOUND_SetPaused(channelB, 1), "pause channelB");
    Fmod375.FSOUND_Update();
    Require(Fmod375.FSOUND_SetPaused(channelB, 0), "resume channelB");
    for (var i = 0; i < 4; i++) Fmod375.FSOUND_Update();
    Thread.Sleep(150);
    Fmod375.FSOUND_Update();

    var playing = new[] { Fmod375.FSOUND_IsPlaying(channelA), Fmod375.FSOUND_IsPlaying(channelB), Fmod375.FSOUND_IsPlaying(streamChannel) };
    var channelsPlaying = Fmod375.FSOUND_GetChannelsPlaying();
    var streamPosition = Fmod375.FSOUND_Stream_GetPosition(stream);
    var left = new byte[4];
    var right = new byte[4];
    Require(Fmod375.FSOUND_GetCurrentLevels(channelA, left, right), "FSOUND_GetCurrentLevels");

    Require(Fmod375.FSOUND_Stream_Stop(stream), "FSOUND_Stream_Stop");
    Require(Fmod375.FSOUND_Stream_Close(stream), "FSOUND_Stream_Close");
    Fmod375.FSOUND_Sample_Free(sample);
    Fmod375.FSOUND_Close();

    var report = new
    {
        result = "pass",
        fmodVersion = Fmod375.FSOUND_GetVersion(),
        processArchitecture = Environment.Is64BitProcess ? "x64" : "x86",
        outputType,
        wav = new { path = Path.GetFileName(wavPath), bytes = wavLength, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(wavPath))).ToLowerInvariant() },
        ogg = new { fileName = Path.GetFileName(oggPath), bytes = new FileInfo(oggPath).Length, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(oggPath))).ToLowerInvariant() },
        channelsPlaying,
        activeBeforeStop = playing,
        streamPositionBytes = streamPosition,
        levelLeft = BitConverter.ToSingle(left),
        levelRight = BitConverter.ToSingle(right),
    };
    Console.WriteLine(JsonSerializer.Serialize(report));
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new { result = "fail", error = error.ToString(), lastError = Fmod375.FSOUND_GetError() }));
    try { Fmod375.FSOUND_Close(); } catch { }
    return 1;
}
