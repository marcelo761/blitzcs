using Blitz3DCS.Audio.Tests.Fmod375Parity;
using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Xunit;
using Xunit.Abstractions;

namespace Blitz3DCS.Audio.Tests;

[Collection(Fmod375Collection.Name)]
public sealed class WasapiLoopbackTests(ITestOutputHelper output)
{
    private static string Fixture(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Fmod375", "fixtures", name);

    internal static string WriteSineWave(string path, double frequencyHz, int sampleRate = 44100, double seconds = 2.0, short amplitude = 16000)
    {
        const short channels = 1;
        const short bits = 16;
        var frames = (int)(sampleRate * seconds);
        using var file = File.Create(path);
        using var writer = new BinaryWriter(file);
        writer.Write("RIFF"u8);
        writer.Write(36 + frames * channels * sizeof(short));
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * bits / 8);
        writer.Write((short)(channels * bits / 8));
        writer.Write(bits);
        writer.Write("data"u8);
        writer.Write(frames * channels * sizeof(short));
        for (var i = 0; i < frames; i++)
            writer.Write((short)(Math.Sin(2 * Math.PI * frequencyHz * i / sampleRate) * amplitude));
        return path;
    }

    [WindowsAudioOutputFact]
    public void Sound_tone_reaches_default_output_and_stops_cleanly()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var wav = Path.Combine(Path.GetTempPath(), $"blitzcs-loopback-440-{Guid.NewGuid():N}.wav");
        WriteSineWave(wav, 440.0, 44100, 3.0, 18000);
        NativeAudio.ResetChannelsForTesting();
        Fmod375.FSOUND_SetOutput(Fmod375.OutputDSound);
        try
        {
            var sound = NativeAudio.LoadSound(wav);
            Assert.NotEqual(0, sound);
            Assert.Equal(1, NativeAudio.LoopSound(sound));

            var channel = NativeAudio.PlaySound(sound);
            Assert.NotEqual(0, channel);
            Thread.Sleep(150);

            var active = WasapiLoopbackCapture.Capture(450);
            var (dominantHz, toneAmp) = active.FindDominantFrequency(200, 1000, 10);
            var active440 = active.GoertzelAmplitude(440.0);
            var endpoint = WasapiLoopbackCapture.Capture(350, endpoint: true);
            var endpoint440 = endpoint.GoertzelAmplitude(440);
            output.WriteLine($"active: rate={active.SampleRate} frames={active.Frames} rms={active.RmsMono:F5} dom={dominantHz:F1}Hz amp={toneAmp:F5} amp440={active440:F5}");
            output.WriteLine($"default endpoint: rate={endpoint.SampleRate} frames={endpoint.Frames} amp440={endpoint440:F5}");

            Assert.True(active.RmsMono > 0.01, $"Expected audible signal on default endpoint, got RMS={active.RmsMono:F6}.");
            Assert.InRange(dominantHz, 430.0, 450.0);
            Assert.True(active440 > 0.01, $"Expected 440 Hz tone energy, got {active440:F6}.");
            Assert.True(endpoint440 > 0.01, $"Expected 440 Hz tone energy on the default endpoint, got {endpoint440:F6}.");

            Assert.Equal(1, NativeAudio.StopChannel(channel));
            Thread.Sleep(250);

            var stopped = WasapiLoopbackCapture.Capture(350);
            var stopped440 = stopped.GoertzelAmplitude(440.0);
            var stoppedEndpoint440 = WasapiLoopbackCapture.Capture(350, endpoint: true).GoertzelAmplitude(440);
            output.WriteLine($"stopped: frames={stopped.Frames} rms={stopped.RmsMono:F5} amp440={stopped440:F5} endpoint440={stoppedEndpoint440:F5}");

            Assert.True(stopped440 < active440 * 0.05, $"Expected 440 Hz tone to drop to silence after StopChannel (active={active440:F6}, stopped={stopped440:F6}).");
            Assert.True(stoppedEndpoint440 < endpoint440 * 0.05,
                $"Expected the 440 Hz tone to drop on the default endpoint (active={endpoint440:F6}, stopped={stoppedEndpoint440:F6}).");
            Assert.True(stopped.RmsMono < active.RmsMono * 0.05 || stopped.RmsMono < 0.002, $"Expected silence after StopChannel (active={active.RmsMono:F6}, stopped={stopped.RmsMono:F6}).");

            NativeAudio.FreeSound(sound);
        }
        finally
        {
            Fmod375.FSOUND_Close();
            NativeAudio.ResetChannelsForTesting();
            File.Delete(wav);
        }
    }

    [WindowsAudioOutputFact]
    public void Sound_defaults_and_channel_controls_change_the_endpoint_signal()
    {
        var wav = Path.Combine(Path.GetTempPath(), $"blitzcs-controls-{Guid.NewGuid():N}.wav");
        WriteSineWave(wav, 440);
        try
        {
            Assert.Equal(1, Fmod375.FSOUND_SetOutput(Fmod375.OutputDSound));
            var sound = NativeAudio.LoadSound(wav);
            Assert.NotEqual(0, sound);
            Assert.Equal(1, NativeAudio.LoopSound(sound));
            Assert.Equal(1, NativeAudio.SoundPitch(sound, 22050));
            Assert.Equal(1, NativeAudio.SoundVolume(sound, 0.5f));
            Assert.Equal(1, NativeAudio.SoundPan(sound, -1));
            var channel = NativeAudio.PlaySound(sound);
            Assert.NotEqual(0, channel);

            Thread.Sleep(150);
            var defaults = WasapiLoopbackCapture.Capture(400);
            var (defaultPitch, _) = defaults.FindDominantFrequency(150, 500, 10);
            output.WriteLine($"defaults: {defaultPitch:F1} Hz L={defaults.RmsLeft:F5} R={defaults.RmsRight:F5}");
            Assert.InRange(defaultPitch, 216, 224);
            Assert.True(defaults.RmsLeft > 0.01 && defaults.RmsRight < defaults.RmsLeft * 0.05);

            Assert.Equal(1, NativeAudio.ChannelVolume(channel, 1));
            Thread.Sleep(150);
            var louder = WasapiLoopbackCapture.Capture(400);
            var gain = SteadyTone(louder, louder.Left, 220) / SteadyTone(defaults, defaults.Left, 220);
            output.WriteLine($"volume gain at 220 Hz: {gain:F4}");
            Assert.InRange(gain, 1.9, 2.1);

            Assert.Equal(1, NativeAudio.ChannelPitch(channel, 44100));
            Assert.Equal(1, NativeAudio.ChannelPan(channel, 1));
            Thread.Sleep(150);
            var live = WasapiLoopbackCapture.Capture(400);
            var (livePitch, _) = live.FindDominantFrequency(150, 500, 10);
            output.WriteLine($"channel: {livePitch:F1} Hz L={live.RmsLeft:F5} R={live.RmsRight:F5}");
            Assert.InRange(livePitch, 436, 444);
            Assert.True(live.RmsLeft < live.RmsRight * 0.05);
            Assert.Equal(1, NativeAudio.StopChannel(channel));
            Assert.Equal(1, NativeAudio.FreeSound(sound));
        }
        finally
        {
            Fmod375.FSOUND_Close();
            NativeAudio.ResetChannelsForTesting();
            File.Delete(wav);
        }

        static double SteadyTone(WasapiLoopbackCapture.CaptureResult capture, float[] channel, double frequency)
        {
            // Startup packets and silence padding can differ between capture clients.
            var frames = capture.SampleRate / 5;
            return capture.GoertzelAmplitude(frequency, channel.AsSpan((channel.Length - frames) / 2, frames));
        }
    }

    [WindowsAudioOutputFact]
    public void Music_playback_reaches_default_output_and_stops_cleanly()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var wav = Path.Combine(Path.GetTempPath(), $"blitzcs-music-660-{Guid.NewGuid():N}.wav");
        WriteSineWave(wav, 660.0, 44100, 3.0, 16000);
        NativeAudio.ResetChannelsForTesting();
        Fmod375.FSOUND_SetOutput(Fmod375.OutputDSound);
        try
        {
            foreach (var (label, path) in new[]
            {
                ("wav", wav),
                ("ogg", Fixture("tone.ogg")),
                ("mp3", Fixture("tone.mp3")),
                ("mod", Fixture("song.mod")),
            })
            {
                var ch = 0;
                var active = WasapiLoopbackCapture.Capture(450, onStarted: () => ch = NativeAudio.PlayMusic(path));
                Assert.NotEqual(0, ch);
                output.WriteLine($"music[{label}]: rms={active.RmsMono:F5} frames={active.Frames}");
                if (label == "wav")
                {
                    var (domHz, _) = active.FindDominantFrequency(300, 1000, 10);
                    var endpoint660 = WasapiLoopbackCapture.Capture(350, endpoint: true).GoertzelAmplitude(660);
                    output.WriteLine($"music[wav] dominant={domHz:F1}Hz endpoint660={endpoint660:F5}");
                    Assert.InRange(domHz, 650.0, 670.0);
                    Assert.True(endpoint660 > 0.01, $"Expected 660 Hz on the default endpoint, got {endpoint660:F6}.");
                }
                Assert.True(active.RmsMono > 0.002, $"Expected audible PlayMusic({label}) output on default endpoint, got RMS={active.RmsMono:F6}.");

                Assert.Equal(1, NativeAudio.StopChannel(ch));
                Thread.Sleep(250);
                var stopped = WasapiLoopbackCapture.Capture(300);
                output.WriteLine($"music[{label}] stopped: rms={stopped.RmsMono:F5}");
                Assert.True(stopped.RmsMono < active.RmsMono * 0.1 || stopped.RmsMono < 0.002, $"Expected PlayMusic({label}) silence after StopChannel (active={active.RmsMono:F6}, stopped={stopped.RmsMono:F6}).");
            }
        }
        finally
        {
            Fmod375.FSOUND_Close();
            NativeAudio.ResetChannelsForTesting();
            File.Delete(wav);
        }
    }

    [WindowsAudioOutputFact]
    public void Spatial_3d_pan_and_attenuation_reach_default_output()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var wav = Path.Combine(Path.GetTempPath(), $"blitzcs-3d-loopback-{Guid.NewGuid():N}.wav");
        WriteSineWave(wav, 520.0, 44100, 3.0, 20000);
        NativeAudio.ResetChannelsForTesting();
        Fmod375.FSOUND_SetOutput(Fmod375.OutputDSound);
        var root = LegacyScene.CreatePivot();
        try
        {
            var sound = LegacyGraphics.Load3DSound(wav);
            Assert.NotEqual(0, sound);
            Assert.Equal(1, NativeAudio.LoopSound(sound));
            Assert.Equal(1, Fmod375.FSOUND_Sample_SetMinMaxDistance(sound, 1f, 100f));
            Assert.NotEqual(0, LegacyGraphics.CreateListener(root, doppler: 0));
            var emitter = LegacyScene.CreatePivot(root);
            LegacyScene.PositionEntity(emitter, -5, 0, 0);
            var channel = LegacyGraphics.EmitSound(sound, emitter);
            Assert.NotEqual(0, channel);

            Thread.Sleep(150);
            var left = WasapiLoopbackCapture.Capture(350);
            var (frequency, _) = left.FindDominantFrequency(300, 900, 10);
            var endpoint520 = WasapiLoopbackCapture.Capture(350, endpoint: true).GoertzelAmplitude(520);
            output.WriteLine($"3d-left: L={left.RmsLeft:F5} R={left.RmsRight:F5} dominant={frequency:F1}Hz endpoint520={endpoint520:F5}");
            Assert.InRange(frequency, 510.0, 530.0);
            Assert.True(endpoint520 > 0.01, $"Expected 520 Hz on the default endpoint, got {endpoint520:F6}.");
            Assert.True(left.RmsLeft > left.RmsRight * 1.5, $"Expected left-dominant 3D audio, got L={left.RmsLeft:F5} R={left.RmsRight:F5}.");

            MoveEmitter(5, 0);
            var right = WasapiLoopbackCapture.Capture(350);
            output.WriteLine($"3d-right: L={right.RmsLeft:F5} R={right.RmsRight:F5}");
            Assert.True(right.RmsRight > right.RmsLeft * 1.5, $"Expected right-dominant 3D audio, got L={right.RmsLeft:F5} R={right.RmsRight:F5}.");

            MoveEmitter(0, 1);
            var near = WasapiLoopbackCapture.Capture(350);

            MoveEmitter(0, 10);
            var far = WasapiLoopbackCapture.Capture(350);
            var ratio = far.RmsMono / Math.Max(near.RmsMono, 1e-6);
            output.WriteLine($"3d-atten: near={near.RmsMono:F5} far={far.RmsMono:F5} ratio={ratio:F3} (expected ~0.10)");
            Assert.InRange(ratio, 0.05, 0.20);

            Assert.Equal(1, NativeAudio.StopChannel(channel));
            Thread.Sleep(250);
            var stopped = WasapiLoopbackCapture.Capture(300);
            output.WriteLine($"3d-stopped: rms={stopped.RmsMono:F5}");
            Assert.True(stopped.RmsMono < near.RmsMono * 0.05 || stopped.RmsMono < 0.002);

            NativeAudio.FreeSound(sound);

            void MoveEmitter(float x, float z)
            {
                LegacyScene.PositionEntity(emitter, x, 0, z);
                LegacyGraphics.UpdateWorld();
                Thread.Sleep(150);
            }
        }
        finally
        {
            LegacyGraphics.FreeEntity(root);
            Fmod375.FSOUND_Close();
            NativeAudio.ResetChannelsForTesting();
            File.Delete(wav);
        }
    }
}
