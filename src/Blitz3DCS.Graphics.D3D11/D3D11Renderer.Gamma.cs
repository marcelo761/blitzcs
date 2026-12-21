using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.DXGI;

namespace Blitz3DCS.Graphics.D3D11;

public enum D3D11GammaApplyStatus
{
    Applied,
    WindowedNoOp,
    NoOutput,
    NotAvailable,
}

/// <summary>Exact Win32 DXGI_GAMMA_CONTROL layout (12,324 bytes: Scale + Offset + 1025 RGB entries).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DxgiGammaControl
{
    public const int MaxControlPoints = 1025;
    public float ScaleR, ScaleG, ScaleB;
    public float OffsetR, OffsetG, OffsetB;
    public fixed float GammaCurve[MaxControlPoints * 3];

    public (float R, float G, float B) GetEntry(int index)
    {
        var o = index * 3;
        return (GammaCurve[o], GammaCurve[o + 1], GammaCurve[o + 2]);
    }
}

/// <summary>Exact Win32 DXGI_GAMMA_CONTROL_CAPABILITIES layout.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DxgiGammaControlCapabilities
{
    public int ScaleAndOffsetSupported;
    public float MaxConvertedValue;
    public float MinConvertedValue;
    public uint NumGammaControlPoints;
    public fixed float ControlPointPositions[DxgiGammaControl.MaxControlPoints];
}

public sealed unsafe partial class D3D11Renderer
{
    private const uint DxgiErrorInvalidCall = 0x887A0001;
    private const uint DxgiErrorUnsupported = 0x887A0004;
    private const uint DxgiErrorNotCurrentlyAvailable = 0x887A0022;
    private const uint EAccessDenied = 0x80070005;

    // IDXGIOutput vtable slots: IUnknown(0..2), IDXGIObject(3..6), IDXGIOutput(7..18).
    private const int IdxgiOutputGetGammaControlCapabilitiesSlot = 13;
    private const int IdxgiOutputSetGammaControlSlot = 14;

    private bool _gammaApplied;
    private D3D11GammaApplyStatus _lastGammaStatus = D3D11GammaApplyStatus.WindowedNoOp;

    public D3D11GammaApplyStatus LastGammaStatus => _lastGammaStatus;

    /// <summary>
    /// Applies a 256-entry RGB gamma ramp (values in [0, 255]) to the containing DXGI output via
    /// <c>IDXGIOutput::SetGammaControl</c> when running in fullscreen mode. In windowed mode this is a no-op,
    /// matching original Blitz3D V1.118.
    /// </summary>
    public D3D11GammaApplyStatus ApplyGammaRamp(
        ReadOnlySpan<float> red,
        ReadOnlySpan<float> green,
        ReadOnlySpan<float> blue,
        bool isFullscreen)
    {
        CheckAccess();
        if (red.Length != 256 || green.Length != 256 || blue.Length != 256)
            throw new ArgumentException("Gamma ramps must contain exactly 256 entries per channel.");

        if (!isFullscreen)
        {
            _lastGammaStatus = D3D11GammaApplyStatus.WindowedNoOp;
            return _lastGammaStatus;
        }

        if (_swapChain is null)
        {
            _lastGammaStatus = D3D11GammaApplyStatus.NoOutput;
            return _lastGammaStatus;
        }

        if (_swapChain.GetContainingOutput(out var output).Failure || output is null)
        {
            _lastGammaStatus = D3D11GammaApplyStatus.NoOutput;
            return _lastGammaStatus;
        }

        using (output)
        {
            var capsResult = GetGammaControlCapabilitiesNative(output, out var caps);
            if (capsResult.Failure)
            {
                _lastGammaStatus = IsGammaUnavailableResult(capsResult)
                    ? D3D11GammaApplyStatus.NotAvailable
                    : throw new SharpGenException(capsResult);
                return _lastGammaStatus;
            }

            var count = (int)Math.Clamp(caps.NumGammaControlPoints, 2u, (uint)DxgiGammaControl.MaxControlPoints);
            var control = BuildDxgiGammaControl(red, green, blue, count, new ReadOnlySpan<float>(caps.ControlPointPositions, count));
            var setResult = SetGammaControlNative(output, in control);
            if (setResult.Failure)
            {
                if (IsGammaUnavailableResult(setResult))
                {
                    // Non-exclusive fullscreen (e.g. borderless window) or denied desktop LUT access.
                    _lastGammaStatus = D3D11GammaApplyStatus.NotAvailable;
                    return _lastGammaStatus;
                }
                throw new SharpGenException(setResult);
            }

            _gammaApplied = true;
            _lastGammaStatus = D3D11GammaApplyStatus.Applied;
            return _lastGammaStatus;
        }
    }

    /// <summary>Restores an identity gamma ramp if a fullscreen ramp was previously applied.</summary>
    public void ResetGammaRampIfApplied()
    {
        if (!_gammaApplied || _swapChain is null) return;
        _gammaApplied = false;
        Span<float> identity = stackalloc float[256];
        for (var i = 0; i < 256; i++) identity[i] = i;
        if (_swapChain.GetContainingOutput(out var output).Failure || output is null) return;
        using (output)
        {
            if (GetGammaControlCapabilitiesNative(output, out var caps).Failure) return;
            var count = (int)Math.Clamp(caps.NumGammaControlPoints, 2u, (uint)DxgiGammaControl.MaxControlPoints);
            var control = BuildDxgiGammaControl(identity, identity, identity, count, new ReadOnlySpan<float>(caps.ControlPointPositions, count));
            _ = SetGammaControlNative(output, in control);
        }
    }

    private static Result GetGammaControlCapabilitiesNative(IDXGIOutput output, out DxgiGammaControlCapabilities caps)
    {
        caps = default;
        var ptr = output.NativePointer;
        var vtable = *(nint**)ptr;
        var fn = (delegate* unmanaged[Stdcall]<nint, DxgiGammaControlCapabilities*, int>)vtable[IdxgiOutputGetGammaControlCapabilitiesSlot];
        fixed (DxgiGammaControlCapabilities* pCaps = &caps)
            return new Result(fn(ptr, pCaps));
    }

    private static Result SetGammaControlNative(IDXGIOutput output, in DxgiGammaControl control)
    {
        var ptr = output.NativePointer;
        var vtable = *(nint**)ptr;
        var fn = (delegate* unmanaged[Stdcall]<nint, DxgiGammaControl*, int>)vtable[IdxgiOutputSetGammaControlSlot];
        fixed (DxgiGammaControl* pControl = &control)
            return new Result(fn(ptr, pControl));
    }

    internal static bool IsGammaUnavailableResult(Result result)
    {
        var code = unchecked((uint)result.Code);
        return code == DxgiErrorNotCurrentlyAvailable || code == DxgiErrorUnsupported || code == EAccessDenied || code == DxgiErrorInvalidCall;
    }

    /// <summary>
    /// Converts 256-entry [0, 255] Blitz3D RGB gamma ramps into an exact Win32 <see cref="DxgiGammaControl"/> struct,
    /// linearly interpolating onto the output's control point positions.
    /// </summary>
    internal static DxgiGammaControl BuildDxgiGammaControl(
        ReadOnlySpan<float> red,
        ReadOnlySpan<float> green,
        ReadOnlySpan<float> blue,
        int controlPointCount,
        ReadOnlySpan<float> controlPointPositions)
    {
        if (red.Length != 256 || green.Length != 256 || blue.Length != 256)
            throw new ArgumentException("Gamma ramps must contain exactly 256 entries per channel.");
        var count = Math.Clamp(controlPointCount, 2, DxgiGammaControl.MaxControlPoints);
        var control = new DxgiGammaControl
        {
            ScaleR = 1f, ScaleG = 1f, ScaleB = 1f,
            OffsetR = 0f, OffsetG = 0f, OffsetB = 0f,
        };
        for (var i = 0; i < count; i++)
        {
            var t = i < controlPointPositions.Length && float.IsFinite(controlPointPositions[i])
                ? Math.Clamp(controlPointPositions[i], 0f, 1f)
                : i / (float)(count - 1);
            var offset = i * 3;
            control.GammaCurve[offset] = SampleRamp(red, t);
            control.GammaCurve[offset + 1] = SampleRamp(green, t);
            control.GammaCurve[offset + 2] = SampleRamp(blue, t);
        }
        return control;
    }

    private static float SampleRamp(ReadOnlySpan<float> ramp, float normalizedPosition)
    {
        var scaled = Math.Clamp(normalizedPosition, 0f, 1f) * 255f;
        var low = (int)MathF.Floor(scaled);
        var high = Math.Min(low + 1, 255);
        var frac = scaled - low;
        var value = ramp[low] + (ramp[high] - ramp[low]) * frac;
        return float.IsFinite(value) ? Math.Clamp(value / 255f, 0f, 1f) : 0f;
    }
}
