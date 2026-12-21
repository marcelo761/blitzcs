using System.Diagnostics;
using Blitz3DCS.Audio.Tests.Fmod375Parity;
using Xunit;
using Xunit.Abstractions;

namespace Blitz3DCS.Audio.Tests;

[Collection(Fmod375Collection.Name)]
public sealed class AudioResourceLeakTests(ITestOutputHelper output)
{
    private const long MaxManagedGrowthBytes = 8L * 1024 * 1024;
    private const long MaxPrivateGrowthBytes = 32L * 1024 * 1024;
    private const int MaxHandleGrowth = 24;

    private static byte[] CreateSilentWav(int sampleRate = 8000, int samples = 800)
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

    [Fact]
    public void Sound_and_channel_create_play_stop_free_cycles_do_not_leak()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"blitzcs_leak_audio_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var wavPath = Path.Combine(tempDir, "beep.wav");
        File.WriteAllBytes(wavPath, CreateSilentWav());
        try
        {
            Fmod375.FSOUND_Close();
            Fmod375.FSOUND_SetOutput((int)Fmod375.OutputNoSound);
            Assert.Equal(1, Fmod375.FSOUND_Init(44100, 64, 0));

            void Cycle()
            {
                var sound = NativeAudio.LoadSound(wavPath);
                Assert.NotEqual(0, sound);
                var channel = NativeAudio.PlaySound(sound);
                Assert.NotEqual(0, channel);
                NativeAudio.ChannelVolume(channel, 0.5f);
                NativeAudio.StopChannel(channel);
                Assert.Equal(1, NativeAudio.FreeSound(sound));
                // Double-free and invalid handles stay safe.
                NativeAudio.FreeSound(sound);
                NativeAudio.FreeSound(0);
            }

            for (var i = 0; i < 5; i++) Cycle();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            using var proc = Process.GetCurrentProcess();
            proc.Refresh();
            var m0 = GC.GetTotalMemory(true);
            var p0 = proc.PrivateMemorySize64;
            var h0 = proc.HandleCount;

            const int cycles = 200;
            for (var i = 0; i < cycles; i++) Cycle();

            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            proc.Refresh();
            var dM = GC.GetTotalMemory(true) - m0;
            var dP = proc.PrivateMemorySize64 - p0;
            var dH = proc.HandleCount - h0;
            output.WriteLine($"Audio ({cycles} cycles): dManaged={dM:N0} B, dPrivate={dP:N0} B, dHandles={dH}");
            Assert.True(dM < MaxManagedGrowthBytes, $"Audio: managed heap grew by {dM:N0} bytes.");
            Assert.True(dP < MaxPrivateGrowthBytes, $"Audio: private bytes grew by {dP:N0} bytes.");
            Assert.True(dH <= MaxHandleGrowth, $"Audio: OS handle count grew by {dH}.");
        }
        finally
        {
            Fmod375.FSOUND_Close();
            NativeAudio.ResetChannelsForTesting();
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
