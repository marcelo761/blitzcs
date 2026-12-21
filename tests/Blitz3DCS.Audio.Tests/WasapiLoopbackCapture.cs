using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Blitz3DCS.Audio.Tests;

/// <summary>
/// Minimal Windows WASAPI loopback recorder using Core Audio COM interfaces directly (no external dependencies).
/// Captures stereo PCM from the default render endpoint or from the test process.
/// </summary>
internal static class WasapiLoopbackCapture
{
    private const int S_OK = 0;
    private const int CLSCTX_ALL = 0x17;
    private const int eRender = 0;
    private const int eConsole = 0;
    private const int AUDCLNT_SHAREMODE_SHARED = 0;
    private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const uint AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
    private const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000;
    private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x00000002;
    private const ushort WAVE_FORMAT_PCM = 1;
    private const ushort WAVE_FORMAT_IEEE_FLOAT = 3;
    private const ushort WAVE_FORMAT_EXTENSIBLE = 0xFFFE;

    private static readonly Guid CLSID_MMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IID_IAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid IID_IAudioCaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    private static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new("00000003-0000-0010-8000-00AA00389B71");

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int ShareMode, uint StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr AudioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
        [PreserveSig] int GetStreamLatency(out long phnsLatency);
        [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
        [PreserveSig] int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
        [PreserveSig] int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        [PreserveSig] int ReleaseBuffer(uint NumFramesRead);
        [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object client);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject { }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed unsafe class ProcessCaptureActivation : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        internal readonly TaskCompletionSource<IAudioClient> Client = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal PropVariantBlob* Parameters { get; private set; }

        internal ProcessCaptureActivation()
        {
            const int processLoopback = 1, includeProcessTree = 0, vtBlob = 65;
            Parameters = (PropVariantBlob*)NativeMemory.Alloc((nuint)(sizeof(PropVariantBlob) + sizeof(AudioClientActivationParams)));
            var process = (AudioClientActivationParams*)(Parameters + 1);
            *process = new AudioClientActivationParams { Type = processLoopback, ProcessId = Environment.ProcessId, Mode = includeProcessTree };
            *Parameters = new PropVariantBlob { TypeAndReserved = vtBlob, Size = sizeof(AudioClientActivationParams), Data = process };
        }

        internal void ReleaseParameters()
        {
            NativeMemory.Free(Parameters);
            Parameters = null;
        }

        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            try
            {
                Check(operation.GetActivateResult(out var result, out var client), "GetActivateResult");
                Check(result, "Process loopback activation");
                Client.SetResult((IAudioClient)client);
            }
            catch (Exception ex)
            {
                Client.SetException(ex);
            }
            finally
            {
                ReleaseParameters();
            }
            return S_OK;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioClientActivationParams
    {
        public int Type;
        public int ProcessId;
        public int Mode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct PropVariantBlob
    {
        public ulong TypeAndReserved;
        public int Size;
        public AudioClientActivationParams* Data;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag;
        public short Channels;
        public int SampleRate, BytesPerSecond;
        public short BlockAlign, BitsPerSample, ExtraSize;
    }

    [DllImport("mmdevapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern unsafe int ActivateAudioInterfaceAsync(string path, in Guid iid, PropVariantBlob* parameters,
        IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation operation);

    [SupportedOSPlatform("windows")]
    private static unsafe IAudioClient ActivateProcessCapture()
    {
        var activation = new ProcessCaptureActivation();
        IActivateAudioInterfaceAsyncOperation operation;
        try
        {
            Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", IID_IAudioClient, activation.Parameters, activation, out operation),
                "ActivateAudioInterfaceAsync");
        }
        catch
        {
            activation.ReleaseParameters();
            throw;
        }
        try
        {
            return activation.Client.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        finally
        {
            Marshal.ReleaseComObject(operation);
        }
    }

    internal sealed record CaptureResult(int SampleRate, float[] Left, float[] Right)
    {
        public int Frames => Left.Length;
        public double RmsLeft => Rms(Left);
        public double RmsRight => Rms(Right);
        public double RmsMono => Rms(Mono());

        public float[] Mono()
        {
            var mono = new float[Left.Length];
            for (var i = 0; i < mono.Length; i++) mono[i] = 0.5f * (Left[i] + Right[i]);
            return mono;
        }

        private static double Rms(float[] samples)
        {
            if (samples.Length == 0) return 0;
            double sum = 0;
            for (var i = 0; i < samples.Length; i++) sum += samples[i] * samples[i];
            return Math.Sqrt(sum / samples.Length);
        }

        /// <summary>Computes Hann-windowed Goertzel amplitude normalized to a sine wave peak at <paramref name="frequencyHz"/>.</summary>
        public double GoertzelAmplitude(double frequencyHz) => GoertzelAmplitude(frequencyHz, Mono());

        public double GoertzelAmplitude(double frequencyHz, ReadOnlySpan<float> x)
        {
            if (x.Length < 16) return 0;
            var omega = 2.0 * Math.PI * frequencyHz / SampleRate;
            var coeff = 2.0 * Math.Cos(omega);
            double s1 = 0, s2 = 0, winSum = 0;
            for (var n = 0; n < x.Length; n++)
            {
                var w = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * n / (x.Length - 1));
                winSum += w;
                var s0 = x[n] * w + coeff * s1 - s2;
                s2 = s1;
                s1 = s0;
            }
            var power = s1 * s1 + s2 * s2 - coeff * s1 * s2;
            return 2.0 * Math.Sqrt(Math.Max(power, 0)) / Math.Max(winSum, 1e-9);
        }

        /// <summary>Finds the dominant frequency in [minHz, maxHz] using coarse-to-fine Hann-windowed Goertzel.</summary>
        public (double FrequencyHz, double Amplitude) FindDominantFrequency(double minHz = 100, double maxHz = 2000, double stepHz = 5)
        {
            double bestFreq = 0, bestAmp = -1;
            for (var f = minHz; f <= maxHz; f += stepHz)
            {
                var amp = GoertzelAmplitude(f);
                if (amp > bestAmp) { bestAmp = amp; bestFreq = f; }
            }
            var fineMin = Math.Max(minHz, bestFreq - stepHz);
            var fineMax = Math.Min(maxHz, bestFreq + stepHz);
            for (var f = fineMin; f <= fineMax; f += 0.5)
            {
                var amp = GoertzelAmplitude(f);
                if (amp > bestAmp) { bestAmp = amp; bestFreq = f; }
            }
            return (bestFreq, bestAmp);
        }
    }

    public static bool HasDefaultOutputDevice(out string reason)
    {
        if (!OperatingSystem.IsWindows())
        {
            reason = "WASAPI is only available on Windows.";
            return false;
        }
        const int endpointNotFound = unchecked((int)0x80070490);
        var type = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator)
            ?? throw new InvalidOperationException("MMDeviceEnumerator COM class is unavailable.");
        var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(type)!;
        try
        {
            var hr = enumerator.GetDefaultAudioEndpoint(eRender, eConsole, out var device);
            if (hr == endpointNotFound)
            {
                reason = "No default WASAPI render endpoint is available.";
                return false;
            }
            Check(hr, "GetDefaultAudioEndpoint");
            Marshal.ReleaseComObject(device);
            reason = "";
            return true;
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }
    }

    public static unsafe CaptureResult Capture(int durationMs, bool endpoint = false, Action? onStarted = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("WASAPI loopback capture requires Windows.");
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        var mixFormat = IntPtr.Zero;
        try
        {
            var processFormat = new WaveFormat
            {
                Tag = WAVE_FORMAT_PCM,
                Channels = 2,
                SampleRate = 44100,
                BytesPerSecond = 44100 * 4,
                BlockAlign = 4,
                BitsPerSample = 16
            };
            IntPtr format;
            if (endpoint)
            {
                var type = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator)
                    ?? throw new InvalidOperationException("MMDeviceEnumerator COM class is unavailable.");
                enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(type)!;
                Check(enumerator.GetDefaultAudioEndpoint(eRender, eConsole, out device), "GetDefaultAudioEndpoint");
                var iidClient = IID_IAudioClient;
                Check(device.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out var clientObj), "IMMDevice.Activate");
                client = (IAudioClient)clientObj;
                Check(client.GetMixFormat(out mixFormat), "IAudioClient.GetMixFormat");
                format = mixFormat;
            }
            else
            {
                client = ActivateProcessCapture();
                format = (nint)(&processFormat);
            }

            var formatTag = (ushort)Marshal.ReadInt16(format, 0);
            var channels = Marshal.ReadInt16(format, 2);
            var sampleRate = Marshal.ReadInt32(format, 4);
            var bitsPerSample = Marshal.ReadInt16(format, 14);
            var isFloat = formatTag == WAVE_FORMAT_IEEE_FLOAT ||
                (formatTag == WAVE_FORMAT_EXTENSIBLE && Marshal.ReadInt16(format, 16) >= 22 &&
                    Marshal.PtrToStructure<Guid>(format + 24) == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT);
            const long hnsPerMs = 10_000;
            using var ready = endpoint ? null : new EventWaitHandle(false, EventResetMode.AutoReset);
            uint flags = endpoint ? AUDCLNT_STREAMFLAGS_LOOPBACK :
                AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM;
            Check(client.Initialize(AUDCLNT_SHAREMODE_SHARED, flags,
                endpoint ? 200 * hnsPerMs : 0, 0, format, IntPtr.Zero), "IAudioClient.Initialize(LOOPBACK)");
            if (ready is not null)
                Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()), "IAudioClient.SetEventHandle");
            var iidCapture = IID_IAudioCaptureClient;
            Check(client.GetService(ref iidCapture, out var captureObj), "IAudioClient.GetService");
            capture = (IAudioCaptureClient)captureObj;

            var targetFrames = Math.Max(1, sampleRate * durationMs / 1000);
            var left = new List<float>(targetFrames);
            var right = new List<float>(targetFrames);

            Check(client.Start(), "IAudioClient.Start");
            try
            {
                onStarted?.Invoke();
                var deadline = Environment.TickCount64 + durationMs;
                while (Environment.TickCount64 < deadline)
                {
                    if (ready is null) Thread.Sleep(10);
                    else ready.WaitOne(10);
                    Drain(capture, channels, bitsPerSample, isFloat, left, right);
                }
                Drain(capture, channels, bitsPerSample, isFloat, left, right);
            }
            finally
            {
                client.Stop();
            }

            // If the endpoint was completely idle and produced fewer frames than the window duration, pad silence.
            while (left.Count < targetFrames)
            {
                left.Add(0);
                right.Add(0);
            }

            return new CaptureResult(sampleRate, left.ToArray(), right.ToArray());
        }
        finally
        {
            if (mixFormat != IntPtr.Zero) Marshal.FreeCoTaskMem(mixFormat);
            if (capture is not null) Marshal.ReleaseComObject(capture);
            if (client is not null) Marshal.ReleaseComObject(client);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    private static unsafe void Drain(IAudioCaptureClient capture, int channels, int bitsPerSample, bool isFloat, List<float> left, List<float> right)
    {
        while (true)
        {
            Check(capture.GetNextPacketSize(out var packetFrames), "IAudioCaptureClient.GetNextPacketSize");
            if (packetFrames == 0) return;
            var hr = capture.GetBuffer(out var data, out var frames, out var flags, out _, out _);
            if (hr < 0) Check(hr, "IAudioCaptureClient.GetBuffer");
            if (hr != S_OK) return;
            try
            {
                var silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || data == IntPtr.Zero;
                if (silent)
                {
                    for (uint i = 0; i < frames; i++) { left.Add(0); right.Add(0); }
                }
                else if (isFloat && bitsPerSample == 32)
                {
                    var samples = (float*)data;
                    for (uint i = 0; i < frames; i++)
                    {
                        var l = samples[i * channels];
                        var r = channels > 1 ? samples[i * channels + 1] : l;
                        left.Add(l);
                        right.Add(r);
                    }
                }
                else if (!isFloat && bitsPerSample == 16)
                {
                    var samples = (short*)data;
                    for (uint i = 0; i < frames; i++)
                    {
                        var l = samples[i * channels] / 32768f;
                        var r = channels > 1 ? samples[i * channels + 1] / 32768f : l;
                        left.Add(l);
                        right.Add(r);
                    }
                }
                else
                {
                    throw new NotSupportedException($"Unsupported WASAPI mix format: {bitsPerSample}-bit, float={isFloat}, channels={channels}.");
                }
            }
            finally
            {
                Check(capture.ReleaseBuffer(frames), "IAudioCaptureClient.ReleaseBuffer");
            }
        }
    }

    private static void Check(int hr, string operation)
    {
        if (hr != S_OK) throw new COMException($"{operation} failed with HRESULT 0x{hr:X8}", hr);
    }
}
