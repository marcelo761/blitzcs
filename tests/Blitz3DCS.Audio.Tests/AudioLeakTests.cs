using System.Diagnostics;
using Blitz3DCS.Audio.Tests.Fmod375Parity;
using Xunit;
using Xunit.Abstractions;

namespace Blitz3DCS.Audio.Tests;

[Collection(Fmod375Collection.Name)]
public sealed class AudioLeakTests(ITestOutputHelper output)
{
    private static string Fixture(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Fmod375", "fixtures", name);

    [Fact]
    public void Ten_thousand_load_play_free_cycles_do_not_leak_memory_or_handles()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        const int warmupCycles = 100;
        const int cycles = 10_000;
        var wav = Fixture("tone22k-mono16.wav");

        NativeAudio.ResetChannelsForTesting();
        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSound);
        try
        {
            Assert.Equal(1, Fmod375.FSOUND_Init(44100, 32, 0));
            var baseObjects = Fmod375.ObjectCountForTesting;

            void RunBatch(int count)
            {
                for (var i = 0; i < count; i++)
                {
                    var sound = (i & 1) == 0 ? NativeAudio.LoadSound(wav) : NativeAudio.Load3DSound(wav);
                    Assert.NotEqual(0, sound);
                    var ch = NativeAudio.PlaySound(sound);
                    Assert.NotEqual(0, ch);
                    Assert.Equal(1, NativeAudio.FreeSound(sound));
                    Assert.Equal(0, NativeAudio.ChannelPlaying(ch));
                }
            }

            RunBatch(warmupCycles);
            Fmod375.FSOUND_Update();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            using var proc = Process.GetCurrentProcess();
            var managedBefore = GC.GetTotalMemory(true);
            proc.Refresh();
            var privateBefore = proc.PrivateMemorySize64;
            var workingBefore = proc.WorkingSet64;
            var objectsBefore = Fmod375.ObjectCountForTesting;

            var sw = Stopwatch.StartNew();
            RunBatch(cycles);
            sw.Stop();

            Fmod375.FSOUND_Update();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var managedAfter = GC.GetTotalMemory(true);
            proc.Refresh();
            var privateAfter = proc.PrivateMemorySize64;
            var workingAfter = proc.WorkingSet64;
            var objectsAfter = Fmod375.ObjectCountForTesting;
            var channelsPlaying = Fmod375.FSOUND_GetChannelsPlaying();

            var managedDeltaMb = (managedAfter - managedBefore) / (1024.0 * 1024.0);
            var privateDeltaMb = (privateAfter - privateBefore) / (1024.0 * 1024.0);
            var workingDeltaMb = (workingAfter - workingBefore) / (1024.0 * 1024.0);

            output.WriteLine($"{cycles} load/play/free cycles in {sw.Elapsed.TotalSeconds:F2}s");
            output.WriteLine($"objects: base={baseObjects} before={objectsBefore} after={objectsAfter}");
            output.WriteLine($"managed: {managedBefore / (1024.0 * 1024.0):F2} -> {managedAfter / (1024.0 * 1024.0):F2} MiB (delta {managedDeltaMb:+0.00;-0.00} MiB)");
            output.WriteLine($"private: {privateBefore / (1024.0 * 1024.0):F2} -> {privateAfter / (1024.0 * 1024.0):F2} MiB (delta {privateDeltaMb:+0.00;-0.00} MiB)");
            output.WriteLine($"working: {workingBefore / (1024.0 * 1024.0):F2} -> {workingAfter / (1024.0 * 1024.0):F2} MiB (delta {workingDeltaMb:+0.00;-0.00} MiB)");

            Assert.Equal(baseObjects, objectsBefore);
            Assert.Equal(baseObjects, objectsAfter);
            Assert.Equal(0, channelsPlaying);
            Assert.True(managedDeltaMb < 8.0, $"Managed heap grew by {managedDeltaMb:F2} MiB over {cycles} cycles.");
            Assert.True(privateDeltaMb < 32.0, $"Private memory grew by {privateDeltaMb:F2} MiB over {cycles} cycles.");
        }
        finally
        {
            Fmod375.FSOUND_Close();
            NativeAudio.ResetChannelsForTesting();
        }
    }

    [Theory]
    [InlineData("tone.ogg")]
    [InlineData("tone.mp3")]
    public void Thousand_stream_and_module_cycles_do_not_leak_handles_or_memory(string streamFixture)
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        const int cycles = 1_000;
        var path = Fixture(streamFixture);
        var mod = Fixture("song.mod");

        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSound);
        try
        {
            Assert.Equal(1, Fmod375.FSOUND_Init(44100, 16, 0));
            var baseObjects = Fmod375.ObjectCountForTesting;

            void RunBatch(int count)
            {
                for (var i = 0; i < count; i++)
                {
                    var st = Fmod375.FSOUND_Stream_Open(path, (int)Fmod375.Mode2D, 0, 0);
                    Assert.NotEqual(0, st);
                    Assert.True(Fmod375.FSOUND_Stream_Play(Fmod375.Free, st) >= 0);
                    Assert.Equal(1, Fmod375.FSOUND_Stream_Stop(st));
                    Assert.Equal(1, Fmod375.FSOUND_Stream_Close(st));

                    var song = Fmod375.FMUSIC_LoadSong(mod);
                    Assert.NotEqual(0, song);
                    Assert.Equal(1, Fmod375.FMUSIC_PlaySong(song));
                    Assert.Equal(1, Fmod375.FMUSIC_StopSong(song));
                    Assert.Equal(1, Fmod375.FMUSIC_FreeSong(song));
                }
            }

            RunBatch(20);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using var proc = Process.GetCurrentProcess();
            var managedBefore = GC.GetTotalMemory(true);
            proc.Refresh();
            var privateBefore = proc.PrivateMemorySize64;

            RunBatch(cycles);

            Fmod375.FSOUND_Update();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var managedAfter = GC.GetTotalMemory(true);
            proc.Refresh();
            var privateAfter = proc.PrivateMemorySize64;

            var managedDeltaMb = (managedAfter - managedBefore) / (1024.0 * 1024.0);
            var privateDeltaMb = (privateAfter - privateBefore) / (1024.0 * 1024.0);
            output.WriteLine($"{cycles} {streamFixture}+MOD cycles: objects {baseObjects} -> {Fmod375.ObjectCountForTesting}, managed delta {managedDeltaMb:+0.00;-0.00} MiB, private delta {privateDeltaMb:+0.00;-0.00} MiB");

            Assert.Equal(baseObjects, Fmod375.ObjectCountForTesting);
            Assert.Equal(0, Fmod375.FSOUND_GetChannelsPlaying());
            Assert.True(managedDeltaMb < 8.0, $"Managed heap grew by {managedDeltaMb:F2} MiB over {cycles} stream+module cycles.");
            Assert.True(privateDeltaMb < 32.0, $"Private memory grew by {privateDeltaMb:F2} MiB over {cycles} stream+module cycles.");
        }
        finally
        {
            Fmod375.FSOUND_Close();
        }
    }
}
