using Blitz3DCS.Graphics.D3D11;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    private static bool _wireframe;
    private static readonly float[] _gammaRed = CreateIdentityGammaRamp();
    private static readonly float[] _gammaGreen = CreateIdentityGammaRamp();
    private static readonly float[] _gammaBlue = CreateIdentityGammaRamp();
    private static readonly float[] _activeGammaRed = CreateIdentityGammaRamp();
    private static readonly float[] _activeGammaGreen = CreateIdentityGammaRamp();
    private static readonly float[] _activeGammaBlue = CreateIdentityGammaRamp();

    /// <summary>Selects wireframe rasterization for all subsequently rendered 3D meshes; 2D drawing is unaffected.</summary>
    public static void WireFrame(int enable)
    {
        CheckThreadIfStarted();
        _wireframe = enable != 0;
    }

    /// <summary>
    /// Selects full-scene multisampling using a sample count supported by color and depth targets.
    /// </summary>
    public static void AntiAlias(int enable)
    {
        CheckThreadIfStarted();
        if (enable == 0 && _renderer is null) return;
        RequireRenderer().SetAntialias(enable != 0);
    }

    /// <summary>Sets the global mip LOD bias used by every texture stage; it resets with each new display.</summary>
    public static void TextureLodBias(float bias)
    {
        CheckThreadIfStarted();
        RequireRenderer().TextureLodBias = bias;
    }

    /// <summary>Returns the number of live texture objects, matching the legacy active texture counter.</summary>
    public static int ActiveTextures()
    {
        CheckThreadIfStarted();
        return Textures.Count;
    }

    /// <summary>Returns the adapter's total dedicated video memory in bytes, saturated to a BASIC integer.</summary>
    public static int TotalVidMem()
    {
        CheckThreadIfStarted();
        return D3D11VideoMemory.ToBasicInteger(RequireRenderer().QueryVideoMemory().Total);
    }

    /// <summary>Returns the video memory still available to this process in bytes, saturated to a BASIC integer.</summary>
    public static int AvailVidMem()
    {
        CheckThreadIfStarted();
        return D3D11VideoMemory.ToBasicInteger(RequireRenderer().QueryVideoMemory().Available);
    }

    /// <summary>Sets a single 0..255 hardware gamma ramp entry per channel; applied on the next UpdateGamma call.</summary>
    public static void SetGamma(int srcRed, int srcGreen, int srcBlue, float destRed, float destGreen, float destBlue)
    {
        CheckThreadIfStarted();
        if ((uint)srcRed < 256u) _gammaRed[srcRed] = ClampGamma(destRed);
        if ((uint)srcGreen < 256u) _gammaGreen[srcGreen] = ClampGamma(destGreen);
        if ((uint)srcBlue < 256u) _gammaBlue[srcBlue] = ClampGamma(destBlue);
    }

    /// <summary>
    /// Commits the staged 256-entry RGB gamma ramps for display output. In fullscreen mode the ramp is pushed to
    /// the output via <c>IDXGIOutput::SetGammaControl</c>; in windowed mode it is a hardware no-op, matching Blitz3D V1.118.
    /// </summary>
    public static void UpdateGamma(int calibrate = 0)
    {
        CheckThreadIfStarted();
        _ = calibrate;
        Array.Copy(_gammaRed, _activeGammaRed, 256);
        Array.Copy(_gammaGreen, _activeGammaGreen, 256);
        Array.Copy(_gammaBlue, _activeGammaBlue, 256);
        _renderer?.ApplyGammaRamp(_activeGammaRed, _activeGammaGreen, _activeGammaBlue, _fullscreen);
    }

    /// <summary>Reads the staged red channel value for a 0..255 gamma ramp index.</summary>
    public static float GammaRed(int red)
    {
        CheckThreadIfStarted();
        return (uint)red < 256u ? _gammaRed[red] : 0f;
    }

    /// <summary>Reads the staged green channel value for a 0..255 gamma ramp index.</summary>
    public static float GammaGreen(int green)
    {
        CheckThreadIfStarted();
        return (uint)green < 256u ? _gammaGreen[green] : 0f;
    }

    /// <summary>Reads the staged blue channel value for a 0..255 gamma ramp index.</summary>
    public static float GammaBlue(int blue)
    {
        CheckThreadIfStarted();
        return (uint)blue < 256u ? _gammaBlue[blue] : 0f;
    }

    private static float ClampGamma(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, 255f) : 0f;

    private static float[] CreateIdentityGammaRamp()
    {
        var ramp = new float[256];
        for (var i = 0; i < 256; i++) ramp[i] = i;
        return ramp;
    }

    internal static void ResetGammaState()
    {
        for (var i = 0; i < 256; i++)
        {
            _gammaRed[i] = i;
            _gammaGreen[i] = i;
            _gammaBlue[i] = i;
            _activeGammaRed[i] = i;
            _activeGammaGreen[i] = i;
            _activeGammaBlue[i] = i;
        }
    }

    internal static bool WireframeForRendering => _wireframe;
    internal static void ResetRenderStateForTesting()
    {
        _wireframe = false;
        ResetGammaState();
    }
}
