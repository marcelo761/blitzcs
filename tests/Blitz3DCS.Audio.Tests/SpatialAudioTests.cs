using System.Runtime.InteropServices;
using Blitz3DCS.Audio.Tests.Fmod375Parity;
using Xunit;
using Xunit.Abstractions;

namespace Blitz3DCS.Audio.Tests;

[Collection(Fmod375Collection.Name)]
public sealed class SpatialAudioTests(ITestOutputHelper output)
{
    private const int MixRate = 44100;
    private const float SpeedOfSound = 340f;

    private static void WriteVec3(Span<byte> buf, float x, float y, float z)
    {
        BitConverter.TryWriteBytes(buf[0..4], x);
        BitConverter.TryWriteBytes(buf[4..8], y);
        BitConverter.TryWriteBytes(buf[8..12], z);
    }

    private static (float X, float Y, float Z) ReadVec3(ReadOnlySpan<byte> buf) =>
        (BitConverter.ToSingle(buf[0..4]), BitConverter.ToSingle(buf[4..8]), BitConverter.ToSingle(buf[8..12]));

    private sealed class MixCapture
    {
        private readonly List<short> _left = [];
        private readonly List<short> _right = [];
        public int CallbackId { get; }

        public MixCapture()
        {
            CallbackId = Fmod375.RegisterCallback(new Fmod375DspCallback(OnMix));
        }

        private void OnMix(Span<short> stereo16, int _)
        {
            for (var i = 0; i + 1 < stereo16.Length; i += 2)
            {
                _left.Add(stereo16[i]);
                _right.Add(stereo16[i + 1]);
            }
        }

        public void Clear()
        {
            _left.Clear();
            _right.Clear();
        }

        public WasapiLoopbackCapture.CaptureResult Snapshot(int skipFrames = 1024)
        {
            var start = Math.Min(skipFrames, _left.Count);
            var count = Math.Max(0, _left.Count - start);
            var l = new float[count];
            var r = new float[count];
            for (var i = 0; i < count; i++)
            {
                l[i] = _left[start + i] / 32768f;
                r[i] = _right[start + i] / 32768f;
            }
            return new WasapiLoopbackCapture.CaptureResult(MixRate, l, r);
        }
    }

    [Fact]
    public void Inverse_distance_attenuation_and_rolloff_match_fmod_model()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var wav = Path.Combine(Path.GetTempPath(), $"blitzcs-atten-{Guid.NewGuid():N}.wav");
        WasapiLoopbackTests.WriteSineWave(wav, 440.0, MixRate, 4.0, 24000);
        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSoundNonRealtime);
        try
        {
            Assert.Equal(1, Fmod375.FSOUND_Init(MixRate, 16, 0));
            var capture = new MixCapture();
            var dsp = Fmod375.FSOUND_DSP_Create(capture.CallbackId, 800, 0);
            Assert.NotEqual(0, dsp);
            Fmod375.FSOUND_DSP_SetActive(dsp, 1);

            const float minDist = 2f, maxDist = 20f;
            var sound = Fmod375.FSOUND_Sample_Load(Fmod375.Free, wav, (int)Fmod375.LoopNormal, 0, 0);
            Assert.NotEqual(0, sound);
            Assert.Equal(1, Fmod375.FSOUND_Sample_SetMinMaxDistance(sound, minDist, maxDist));

            Span<byte> pos = stackalloc byte[12];
            Span<byte> vel = stackalloc byte[12];
            WriteVec3(pos, 0, 0, 0);
            WriteVec3(vel, 0, 0, 0);
            Fmod375.FSOUND_3D_Listener_SetAttributes(pos, vel, 0, 0, 1, 0, 1, 0);
            Fmod375.FSOUND_3D_SetDistanceFactor(1f);
            Fmod375.FSOUND_3D_SetDopplerFactor(0f);

            var ch = Fmod375.FSOUND_PlaySoundEx(Fmod375.Free, sound, 0, 1);
            Assert.True(ch >= 0);
            WriteVec3(pos, 0, 0, minDist);
            Fmod375.FSOUND_3D_SetAttributes(ch, pos, vel);
            Fmod375.FSOUND_SetPaused(ch, 0);

            double MeasureAt(float distance, float rolloff)
            {
                Fmod375.FSOUND_3D_SetRolloffFactor(rolloff);
                Span<byte> p = stackalloc byte[12];
                Span<byte> v = stackalloc byte[12];
                WriteVec3(p, 0, 0, distance);
                WriteVec3(v, 0, 0, 0);
                Fmod375.FSOUND_3D_SetAttributes(ch, p, v);
                // Warm up past FMOD's volume ramp so the measured frames are steady state.
                for (var i = 0; i < 6; i++) Fmod375.FSOUND_Update();
                capture.Clear();
                for (var i = 0; i < 8; i++) Fmod375.FSOUND_Update();
                return capture.Snapshot(0).RmsMono;
            }

            var refRms = MeasureAt(minDist, 1f);
            Assert.True(refRms > 0.1, $"Expected strong reference RMS at minDist, got {refRms:F5}");

            foreach (var (distance, rolloff, expectedGain) in new[]
            {
                (1f, 1f, 1.0),
                (2f, 1f, 1.0),
                (4f, 1f, 0.5),
                (8f, 1f, 0.25),
                (20f, 1f, 0.10),
                (40f, 1f, 0.10), // clamped at maxDist
                (4f, 2f, 2.0 / (2.0 + 2.0 * (4.0 - 2.0))), // 0.333
                (10f, 0f, 1.0), // rolloff = 0 disables attenuation
            })
            {
                var rms = MeasureAt(distance, rolloff);
                var gain = rms / refRms;
                output.WriteLine($"d={distance,4:F1} rolloff={rolloff:F1} measured={gain:F4} expected={expectedGain:F4}");
                Assert.InRange(gain, expectedGain - 0.04, expectedGain + 0.04);
            }

            Fmod375.FSOUND_StopSound(ch);
            Fmod375.FSOUND_DSP_Free(dsp);
            Fmod375.FSOUND_Sample_Free(sound);
        }
        finally
        {
            Fmod375.FSOUND_Close();
            File.Delete(wav);
        }
    }

    [Fact]
    public void Stereo_panning_tracks_emitter_and_listener_orientation()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var wav = Path.Combine(Path.GetTempPath(), $"blitzcs-pan-{Guid.NewGuid():N}.wav");
        WasapiLoopbackTests.WriteSineWave(wav, 440.0, MixRate, 4.0, 24000);
        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSoundNonRealtime);
        try
        {
            Assert.Equal(1, Fmod375.FSOUND_Init(MixRate, 16, 0));
            var capture = new MixCapture();
            var dsp = Fmod375.FSOUND_DSP_Create(capture.CallbackId, 800, 0);
            Fmod375.FSOUND_DSP_SetActive(dsp, 1);

            var sound = Fmod375.FSOUND_Sample_Load(Fmod375.Free, wav, (int)Fmod375.LoopNormal, 0, 0);
            Fmod375.FSOUND_Sample_SetMinMaxDistance(sound, 1f, 100f);
            Fmod375.FSOUND_3D_SetDopplerFactor(0f);

            var ch = Fmod375.FSOUND_PlaySoundEx(Fmod375.Free, sound, 0, 0);
            Assert.True(ch >= 0);

            WasapiLoopbackCapture.CaptureResult Measure(float lx, float ly, float lz, float fx, float fy, float fz, float ex, float ey, float ez)
            {
                Span<byte> lp = stackalloc byte[12];
                Span<byte> ep = stackalloc byte[12];
                Span<byte> zero = stackalloc byte[12];
                WriteVec3(lp, lx, ly, lz);
                WriteVec3(ep, ex, ey, ez);
                WriteVec3(zero, 0, 0, 0);
                Fmod375.FSOUND_3D_Listener_SetAttributes(lp, zero, fx, fy, fz, 0, 1, 0);
                Fmod375.FSOUND_3D_SetAttributes(ch, ep, zero);
                for (var i = 0; i < 6; i++) Fmod375.FSOUND_Update();
                capture.Clear();
                for (var i = 0; i < 8; i++) Fmod375.FSOUND_Update();
                return capture.Snapshot(0);
            }

            var left = Measure(0, 0, 0, 0, 0, 1, -5, 0, 0);
            output.WriteLine($"left:  L={left.RmsLeft:F4} R={left.RmsRight:F4}");
            Assert.True(left.RmsLeft > left.RmsRight * 2.0);

            var right = Measure(0, 0, 0, 0, 0, 1, 5, 0, 0);
            output.WriteLine($"right: L={right.RmsLeft:F4} R={right.RmsRight:F4}");
            Assert.True(right.RmsRight > right.RmsLeft * 2.0);

            var front = Measure(0, 0, 0, 0, 0, 1, 0, 0, 5);
            output.WriteLine($"front: L={front.RmsLeft:F4} R={front.RmsRight:F4}");
            Assert.True(Math.Abs(front.RmsLeft - front.RmsRight) <= Math.Max(front.RmsLeft, front.RmsRight) * 0.05);

            // Rotating listener to face +X puts (0, 0, 5) to the listener's left.
            var rotated = Measure(0, 0, 0, 1, 0, 0, 0, 0, 5);
            output.WriteLine($"rotated-left: L={rotated.RmsLeft:F4} R={rotated.RmsRight:F4}");
            Assert.True(rotated.RmsLeft > rotated.RmsRight * 2.0);

            Fmod375.FSOUND_StopSound(ch);
            Fmod375.FSOUND_DSP_Free(dsp);
            Fmod375.FSOUND_Sample_Free(sound);
        }
        finally
        {
            Fmod375.FSOUND_Close();
            File.Delete(wav);
        }
    }

    [Fact]
    public void Doppler_shift_matches_radial_velocity_of_moving_emitter_and_listener()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        const double sourceHz = 1000.0;
        var wav = Path.Combine(Path.GetTempPath(), $"blitzcs-doppler-{Guid.NewGuid():N}.wav");
        WasapiLoopbackTests.WriteSineWave(wav, sourceHz, MixRate, 4.0, 22000);
        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSoundNonRealtime);
        try
        {
            Assert.Equal(1, Fmod375.FSOUND_Init(MixRate, 16, 0));
            var capture = new MixCapture();
            var dsp = Fmod375.FSOUND_DSP_Create(capture.CallbackId, 800, 0);
            Fmod375.FSOUND_DSP_SetActive(dsp, 1);

            var sound = Fmod375.FSOUND_Sample_Load(Fmod375.Free, wav, (int)Fmod375.LoopNormal, 0, 0);
            Fmod375.FSOUND_Sample_SetMinMaxDistance(sound, 10f, 1000f);
            Fmod375.FSOUND_3D_SetDistanceFactor(1f);
            Fmod375.FSOUND_3D_SetRolloffFactor(0f);

            var ch = Fmod375.FSOUND_PlaySoundEx(Fmod375.Free, sound, 0, 0);
            Assert.True(ch >= 0);

            double MeasureFrequency(float doppler, float listenerVelZ, float emitterVelZ)
            {
                Fmod375.FSOUND_3D_SetDopplerFactor(doppler);
                Span<byte> lp = stackalloc byte[12];
                Span<byte> lv = stackalloc byte[12];
                Span<byte> ep = stackalloc byte[12];
                Span<byte> ev = stackalloc byte[12];
                WriteVec3(lp, 0, 0, 0);
                WriteVec3(lv, 0, 0, listenerVelZ);
                WriteVec3(ep, 0, 0, 10);
                WriteVec3(ev, 0, 0, emitterVelZ);
                Fmod375.FSOUND_3D_Listener_SetAttributes(lp, lv, 0, 0, 1, 0, 1, 0);
                Fmod375.FSOUND_3D_SetAttributes(ch, ep, ev);
                for (var i = 0; i < 6; i++) Fmod375.FSOUND_Update();
                capture.Clear();
                for (var i = 0; i < 16; i++) Fmod375.FSOUND_Update();
                var snap = capture.Snapshot(0);
                var (freq, _) = snap.FindDominantFrequency(600, 1600, 5);
                return freq;
            }

            // Emitter approaching at 85 m/s: FMOD Core uses f' = f * (c + v_approach) / c = 1000 * (340 + 85) / 340 = 1250 Hz.
            var approaching = MeasureFrequency(1f, 0f, -85f);
            output.WriteLine($"emitter approaching 85 m/s:  measured={approaching:F1}Hz expected=1250.0Hz");
            Assert.InRange(approaching, 1240.0, 1260.0);

            // Emitter receding at 85 m/s: f' = f * (c - v_recede) / c = 750 Hz.
            var receding = MeasureFrequency(1f, 0f, 85f);
            output.WriteLine($"emitter receding 85 m/s:     measured={receding:F1}Hz expected=750.0Hz");
            Assert.InRange(receding, 740.0, 760.0);

            // Listener approaching stationary emitter at 85 m/s: f' = 1250 Hz.
            var listenerApproach = MeasureFrequency(1f, 85f, 0f);
            output.WriteLine($"listener approaching 85 m/s: measured={listenerApproach:F1}Hz expected=1250.0Hz");
            Assert.InRange(listenerApproach, 1240.0, 1260.0);

            // Half Doppler scale: 1000 * (340 + 0.5 * 85) / 340 = 1125 Hz.
            var halfDoppler = MeasureFrequency(0.5f, 0f, -85f);
            output.WriteLine($"doppler=0.5 emitter -85 m/s: measured={halfDoppler:F1}Hz expected=1125.0Hz");
            Assert.InRange(halfDoppler, 1115.0, 1135.0);

            // Transitioning Doppler factor to 0 while playing must immediately reset pitch to sourceHz.
            var disabled = MeasureFrequency(0f, 0f, -85f);
            output.WriteLine($"doppler=0 (live transition): measured={disabled:F1}Hz expected=1000.0Hz");
            Assert.InRange(disabled, 990.0, 1010.0);

            // GetAttributes must still return the caller's real velocity even while doppler=0.
            Span<byte> outPos = stackalloc byte[12];
            Span<byte> outVel = stackalloc byte[12];
            Assert.Equal(1, Fmod375.FSOUND_3D_GetAttributes(ch, outPos, outVel));
            Assert.Equal((0f, 0f, -85f), ReadVec3(outVel));

            // Transitioning Doppler factor back from 0 to 1 must immediately restore the shift.
            var restored = MeasureFrequency(1f, 0f, -85f);
            output.WriteLine($"doppler=1 (after 0):         measured={restored:F1}Hz expected=1250.0Hz");
            Assert.InRange(restored, 1240.0, 1260.0);

            Fmod375.FSOUND_StopSound(ch);
            Fmod375.FSOUND_DSP_Free(dsp);
            Fmod375.FSOUND_Sample_Free(sound);
        }
        finally
        {
            Fmod375.FSOUND_Close();
            File.Delete(wav);
        }
    }

    [Fact]
    public void Get_3d_attributes_rejects_2d_voice_and_roundtrips_3d_voice()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var wav = Path.Combine(Path.GetTempPath(), $"blitzcs-3dattr-{Guid.NewGuid():N}.wav");
        WasapiLoopbackTests.WriteSineWave(wav, 440.0, MixRate, 1.0, 10000);
        Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSoundNonRealtime);
        try
        {
            Assert.Equal(1, Fmod375.FSOUND_Init(MixRate, 16, 0));
            var s2d = NativeAudio.LoadSound(wav);
            var s3d = NativeAudio.Load3DSound(wav);
            var c2d = Fmod375.FSOUND_PlaySound(Fmod375.Free, s2d);
            var c3d = Fmod375.FSOUND_PlaySound(Fmod375.Free, s3d);

            Span<byte> pos = stackalloc byte[12];
            Span<byte> vel = stackalloc byte[12];
            WriteVec3(pos, 3, 4, 5);
            WriteVec3(vel, -1, 2, -3);

            Assert.Equal(1, Fmod375.FSOUND_3D_SetAttributes(c2d, pos, vel));
            Assert.Equal(0, Fmod375.FSOUND_3D_GetAttributes(c2d, pos, vel));

            Assert.Equal(1, Fmod375.FSOUND_3D_SetAttributes(c3d, pos, vel));
            Span<byte> outPos = stackalloc byte[12];
            Span<byte> outVel = stackalloc byte[12];
            Assert.Equal(1, Fmod375.FSOUND_3D_GetAttributes(c3d, outPos, outVel));
            Assert.Equal((3f, 4f, 5f), ReadVec3(outPos));
            Assert.Equal((-1f, 2f, -3f), ReadVec3(outVel));

            Fmod375.FSOUND_Sample_Free(s2d);
            Fmod375.FSOUND_Sample_Free(s3d);
        }
        finally
        {
            Fmod375.FSOUND_Close();
            File.Delete(wav);
        }
    }
}
