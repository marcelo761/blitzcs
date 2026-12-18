using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Blitz3DCS.Engine;

namespace Blitz3DCS.Engine.Windows;

/// <summary>
/// The commands of the Blitz3D userlibs FastText, FastExt and FastPointer, implemented on this runtime.
/// Mods declare them in .decls files and call them through bridge files such as FastText_Unicode.bb and
/// FastExt.bb; the compiler binds the declared names here instead of loading the 32-bit DirectX 7 DLLs.
/// Text, buffers, texture blends, bump power, LOD bias and threads work. FastExt's DirectX 7 extras
/// (post-processing, clip planes, render groups, anisotropy, colour filters) accept the call and do nothing.
/// </summary>
public static partial class LegacyGraphics
{
    // ---- FastText ----

    private static int _textBackground = -1;

    public static int LoadFont_(string name, int height, int bold, int italic, int underline, float angle, int smooth, int encoding) =>
        LoadFont(FastTextString(name, encoding), height, bold, italic, underline);

    public static int SetFont_(int font) { SetFont(font); return 0; }
    public static int FreeFont_(int font) { FreeFont(font); return 0; }
    public static int FontWidth_() => FontWidth();
    public static int FontHeight_() => FontHeight();

    /// <summary>Draws text aligned left/centre/right (0/1/2) and top/middle/bottom/baseline (0/1/2/3).</summary>
    public static int Text_(int x, int y, string text, int alignX, int alignY, int encoding)
    {
        text = FastTextString(text, encoding);
        var width = StringWidth(text);
        var height = FontHeight();
        var left = alignX switch { 1 => x - width / 2, 2 => x - width, _ => x };
        var top = alignY switch { 1 => y - height / 2, 2 or 3 => y - height, _ => y };
        if (_textBackground >= 0)
        {
            int red = ColorRed(), green = ColorGreen(), blue = ColorBlue();
            Color((_textBackground >> 16) & 255, (_textBackground >> 8) & 255, _textBackground & 255);
            Rect(left, top, width, height);
            Color(red, green, blue);
        }
        Text(left, top, text);
        return 0;
    }

    /// <summary>
    /// Draws text wrapped to a rectangle and returns the height it takes. Format: 0 left, 1 centre, 2 right,
    /// plus 256 to keep each line whole, 512 to draw lines below the rectangle, 1024 to only measure.
    /// </summary>
    public static int TextRect_(int x, int y, int width, int height, string text, int format, int encoding)
    {
        text = FastTextString(text, encoding);
        var lines = WrapText(text, width, (format & 256) != 0);
        var lineHeight = FontHeight();
        if ((format & 1024) == 0)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var top = y + i * lineHeight;
                if ((format & 512) == 0 && top + lineHeight > y + height) break;
                var lineWidth = StringWidth(lines[i]);
                var left = (format & 3) switch { 1 => x + (width - lineWidth) / 2, 2 => x + width - lineWidth, _ => x };
                Text_(left, top, lines[i], 0, 0, 0);
            }
        }
        return lines.Count * lineHeight;
    }

    /// <summary>Fills the box behind later text with a colour; -1 turns the background off.</summary>
    public static void TextBackground_(int red, int green, int blue) =>
        _textBackground = red < 0 || green < 0 || blue < 0 ? -1 : (red & 255) << 16 | (green & 255) << 8 | (blue & 255);

    public static int StringWidth_(string text, int encoding) => StringWidth(FastTextString(text, encoding));
    public static int StringHeight_(string text, int encoding) => StringHeight(FastTextString(text, encoding));

    /// <summary>
    /// FastText's Unicode encoding (1) reads the string's bytes as UTF-8. Strings that are not valid
    /// UTF-8 are drawn as they are. The font draws Windows-1252 characters only.
    /// </summary>
    private static string FastTextString(string text, int encoding)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (encoding == 0 || !text.Any(c => c >= 0x80) || text.Any(c => c > 0xFF)) return text;
        try { return new UTF8Encoding(false, true).GetString(Encoding.Latin1.GetBytes(text)); }
        catch (DecoderFallbackException) { return text; }
    }

    private static List<string> WrapText(string text, int width, bool keepLinesWhole)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (keepLinesWhole || width <= 0) { lines.Add(paragraph); continue; }
            var line = "";
            foreach (var word in paragraph.Split(' '))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && StringWidth(candidate) > width) { lines.Add(line); line = word; }
                else line = candidate;
            }
            lines.Add(line);
        }
        return lines;
    }

    // ---- FastExt ----

    private const int FastExtBump = 0x1603, FastExtBumpLuminance = 0x1703, FastExtAlphaModulate = 0x0404;
    private static readonly HashSet<int> BumpTextures = [];
    private static float _bumpPower;
    private static bool _bumpEnabled = true;

    /// <summary>The FastExt.bb version whose commands this runtime implements.</summary>
    public static string ExtVersion() => "1.17";

    /// <summary>Ignores the Direct3D 7 device: this runtime draws with its own renderer.</summary>
    public static int InitExt_(int direct3DDevice7, int backBuffer, ReadOnlySpan<byte> driverCaps) => 1;
    public static int DeInitExt_() => 0;

    /// <summary>Selects a buffer and returns the previous one; -1 only returns the current buffer.</summary>
    public static int SetBuffer_(int buffer)
    {
        var previous = GraphicsBuffer();
        if (buffer != -1) SetBuffer(buffer);
        return previous;
    }

    /// <summary>Sets the clear colour. Alpha and the depth value are not supported.</summary>
    public static int ClsColor_(int red, int green, int blue, int alpha, float zValue) { ClsColor(red, green, blue); return 0; }

    /// <summary>Clears color and depth independently on the selected buffer.</summary>
    public static int Cls_(int clearColor, int clearZBuffer)
    {
        ClearSelectedBuffer(_clsColor.R / 255f, _clsColor.G / 255f, _clsColor.B / 255f,
            clearColor != 0, clearZBuffer != 0);
        return 0;
    }

    public static int Wireframe_(int enable) { WireFrame(enable != 0 ? 1 : 0); return 0; }

    /// <summary>Turns bump mapping on (1) or off (0) and returns the previous state; -1 only returns it.</summary>
    public static int Bump_(int enable)
    {
        var previous = _bumpEnabled ? 1 : 0;
        if (enable != -1) { _bumpEnabled = enable != 0; UpdateBumpTextures(); }
        return previous;
    }

    /// <summary>Sets how strongly bump textures (TextureBlend with FE_BUMP) bend the next texture.</summary>
    public static int BumpPower(float power) { _bumpPower = power; UpdateBumpTextures(); return 0; }

    /// <summary>
    /// Sets a FastExt blend. Blitz3D modes keep their meaning, FE_BUMP uses bump mode 6 with BumpPower,
    /// and FE_ALPHAMODULATE multiplies. Other DirectX 7 combinations keep the texture's current blend.
    /// </summary>
    public static int TextureBlend_(int texture, int blend)
    {
        if (blend is FastExtBump or FastExtBumpLuminance)
        {
            TextureBlend(texture, 6);
            BumpTextures.Add(texture);
            SetBumpMatrix(texture);
        }
        else if (blend is 0 or 1 or 2 or 3 or 5 or 6 || blend == FastExtAlphaModulate)
        {
            TextureBlend(texture, blend == FastExtAlphaModulate ? 2 : blend);
            BumpTextures.Remove(texture);
        }
        return 0;
    }

    public static int FreeTexture_(int texture, int textureBuffer)
    {
        BumpTextures.Remove(texture);
        FreeTexture(texture);
        return 0;
    }

    public static int TextureLodBias_(float bias, int index) { TextureLodBias(bias); return 0; }

    /// <summary>Copies a rectangle between buffers, scaling it to the destination size.</summary>
    public static int CopyRectStretch(int sourceX, int sourceY, int sourceWidth, int sourceHeight,
        int destinationX, int destinationY, int destinationWidth, int destinationHeight, int sourceBuffer, int destinationBuffer)
    {
        CheckThreadIfStarted();
        if (sourceWidth <= 0 || sourceHeight <= 0 || destinationWidth <= 0 || destinationHeight <= 0) return 0;
        var source = GetBuffer(ResolveBufferHandle(sourceBuffer));
        var destination = GetBuffer(ResolveBufferHandle(destinationBuffer));
        source.Lock();
        try
        {
            destination.Lock();
            try
            {
                var from = source.LockedPixels!;
                var to = destination.LockedPixels!;
                for (var y = 0; y < destinationHeight; y++)
                {
                    var sy = sourceY + (int)((long)y * sourceHeight / destinationHeight);
                    for (var x = 0; x < destinationWidth; x++)
                    {
                        var sx = sourceX + (int)((long)x * sourceWidth / destinationWidth);
                        if (!InBounds(source, sx, sy) || !InBounds(destination, destinationX + x, destinationY + y)) continue;
                        from.AsSpan(PixelOffset(source, sx, sy), 4).CopyTo(to.AsSpan(PixelOffset(destination, destinationX + x, destinationY + y), 4));
                    }
                }
            }
            finally { destination.Unlock(); }
        }
        finally { source.Unlock(); }
        return 0;
    }

    public static int ParentEntity(int entity) => LegacyScene.GetParent(entity);

    /// <summary>Starts a program and ends this one.</summary>
    public static int ExecAndExit_(string file, string command, string workingDirectory)
    {
        var start = new ProcessStartInfo(file, command) { UseShellExecute = true };
        if (!string.IsNullOrEmpty(workingDirectory)) start.WorkingDirectory = workingDirectory;
        Process.Start(start);
        Environment.Exit(0);
        return 0;
    }

    // DirectX 7 extras: accepted and ignored. InitPostprocess_ returns 0 so FastExt.bb frees its textures.
    public static int TextureAnisotropy_(int level, int index) => 0;
    public static int ColorFilter_(int red, int green, int blue, int alpha) => 0;
    public static int RenderEntity_(int entity, int camera, float tween, int clearViewport, int cameraSystem) => 0;
    public static int RenderGroup_(int group, int camera, float tween, int clearViewport, int pivotSystem) => 0;
    public static int CreateClipplane_(float x1, float y1, float z1, float x2, float y2, float z2, float x3, float y3, float z3) => 0;
    public static int AlignClipplane_(int clipplane, float x1, float y1, float z1, float x2, float y2, float z2, float x3, float y3, float z3) => 0;
    public static int InitPostprocess_(int buffer0, int buffer1, int buffer2, int buffer3, int buffer4, int buffer5) => 0;
    public static int RenderPostprocess_(int flags, int x, int y, int width, int height) => 0;
    public static int CustomPostprocessDOF_(float near, float far, int direction, int level, float blur, int quality) => 0;
    public static int CustomPostprocessGlow_(float alpha, int darkPasses, int blurPasses, float blur, int quality, int red, int green, int blue, int alphaTexture) => 0;
    public static int CustomPostprocessBlur_(float alpha, int blurPasses, float blur, int quality, int red, int green, int blue, int alphaTexture) => 0;
    public static int CustomPostprocessInverse_(float alpha, int red, int green, int blue, int alphaTexture) => 0;
    public static int CustomPostprocessGrayscale_(float alpha, float brightness, int method, int alphaTexture) => 0;
    public static int CustomPostprocessContrast_(float alpha, int method, int red, int green, int blue, int alphaTexture) => 0;
    public static int CustomPostprocessBlurDirectional_(float angle, float alpha, int blurPasses, float blurDistance, int quality, int red, int green, int blue, int alphaTexture) => 0;
    public static int CustomPostprocessBlurZoom_(float centerX, float centerY, float zoomFactor, float alpha, int blurPasses, int quality, int red, int green, int blue, int alphaTexture) => 0;
    public static int CustomPostprocessBlurSpin_(float centerX, float centerY, float spinAngle, float alpha, int blurPasses, int quality, int red, int green, int blue, int alphaTexture) => 0;
    public static int CustomPostprocessBlurMotion_(float alpha, float originX, float originY, float handleX, float handleY, float scaleX, float scaleY, float angle, int blend, int red, int green, int blue, int alphaTexture) => 0;
    public static int CustomPostprocessOverlay_(float alpha, int blend, int red, int green, int blue, int alphaTexture) => 0;
    public static int CustomPostprocessRays_(float centerX, float centerY, float zoomFactor, float alpha, int darkPasses, int blurPasses, int quality, int red, int green, int blue, int alphaTexture) => 0;

    private static void ResetFastLibs()
    {
        _textBackground = -1;
        BumpTextures.Clear();
        _bumpPower = 0;
        _bumpEnabled = true;
        int[] threads;
        lock (FunctionPointers) threads = [.. FastThreads.Keys];
        foreach (var thread in threads) FreeThread(thread);
        lock (FunctionPointers) FunctionPointers.Clear();
    }

    private static void UpdateBumpTextures()
    {
        foreach (var texture in BumpTextures.ToArray())
            if (Textures.ContainsKey(texture)) SetBumpMatrix(texture);
            else BumpTextures.Remove(texture);
    }

    private static void SetBumpMatrix(int texture)
    {
        var power = _bumpEnabled ? _bumpPower : 0;
        TextureBumpEnvMat(texture, 0, 0, power);
        TextureBumpEnvMat(texture, 1, 1, power);
    }

    // ---- FastPointer ----

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FastThreadEntry(int value);

    private sealed class FastThread(Thread thread)
    {
        public Thread Thread { get; } = thread;
        public volatile bool StopRequested;
    }

    private sealed class FastThreadStopped : Exception;

    private static readonly Dictionary<int, nint> FunctionPointers = [];
    private static readonly Dictionary<int, FastThread> FastThreads = [];
    private static int _nextFastPointerHandle = 1;
    [ThreadStatic] private static FastThread? _currentFastThread;

    /// <summary>
    /// FastPointer needs the call to be followed by <c>Goto label : Target() : .label</c>; the compiler
    /// then calls <see cref="FunctionPointer__Followup"/> with Target.
    /// </summary>
    public static int FunctionPointer() =>
        throw new NotSupportedException("FunctionPointer() must be followed by 'Goto label', a call to the target function, and '.label'.");

    public static int FunctionPointer__Followup(nint target)
    {
        lock (FunctionPointers)
        {
            var handle = _nextFastPointerHandle++;
            FunctionPointers[handle] = target;
            return handle;
        }
    }

    /// <summary>
    /// Runs a BASIC function on a new thread, passing value as its first argument. The thread may use
    /// graphics commands; the program must not draw from two threads at once, as with FastPointer.
    /// </summary>
    public static int CreateThread(int function, int value)
    {
        nint target;
        lock (FunctionPointers)
            if (!FunctionPointers.TryGetValue(function, out target)) return 0;
        FastThread? state = null;
        var thread = new Thread(() =>
        {
            _currentFastThread = state;
            try { CallFunctionPointer(target, value); }
            catch (FastThreadStopped) { }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Console.Error.WriteLine($"BlitzCS thread {Thread.CurrentThread.Name} stopped: {ex.Message}"); }
        }) { IsBackground = true };
        state = new FastThread(thread);
        int handle;
        lock (FunctionPointers)
        {
            handle = _nextFastPointerHandle++;
            FastThreads[handle] = state;
        }
        thread.Name = "FastPointer " + handle;
        thread.Start();
        return handle;
    }

    /// <summary>Waits up to timeout milliseconds (negative waits forever); returns 1 when the thread has ended.</summary>
    public static int WaitThread(int thread, int timeout)
    {
        var state = FindFastThread(thread);
        if (state is null) return 1;
        return state.Thread.Join(timeout < 0 ? Timeout.Infinite : timeout) ? 1 : 0;
    }

    public static int IsThread(int thread) => FindFastThread(thread)?.Thread.IsAlive == true ? 1 : 0;

    /// <summary>
    /// Stops a thread: it ends at its next graphics command. Waits up to five seconds for it.
    /// </summary>
    public static int FreeThread(int thread)
    {
        FastThread? state;
        lock (FunctionPointers)
            if (!FastThreads.Remove(thread, out state)) return 0;
        state.StopRequested = true;
        if (state.Thread != Thread.CurrentThread) state.Thread.Join(TimeSpan.FromSeconds(5));
        return 1;
    }

    private static FastThread? FindFastThread(int thread)
    {
        lock (FunctionPointers) return FastThreads.GetValueOrDefault(thread);
    }

    /// <summary>
    /// Calls the BASIC function behind a pointer that compiled code made with GetFunctionPointerForDelegate.
    /// .NET hands back that delegate, so the call stays managed: exceptions such as RuntimeError and
    /// FreeThread's stop pass through normally, and the function may take no argument or a float.
    /// </summary>
    private static int CallFunctionPointer(nint target, int value)
    {
        var callback = Marshal.GetDelegateForFunctionPointer(target, typeof(FastThreadEntry));
        if (callback is FastThreadEntry native) return native(value);
        var parameters = callback.Method.GetParameters();
        var arguments = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
            arguments[i] = parameters[i].ParameterType == typeof(float) ? (object)(i == 0 ? value : 0f) : (object)(i == 0 ? value : 0);
        var result = callback.Method.Invoke(callback.Target, System.Reflection.BindingFlags.DoNotWrapExceptions, null, arguments, null);
        return result switch { int number => number, float number => (int)number, _ => 0 };
    }

    /// <summary>
    /// True on a FastPointer thread, which may use graphics commands. A thread that FreeThread stopped
    /// ends here, at its next graphics command.
    /// </summary>
    private static bool OnFastPointerThread()
    {
        var state = _currentFastThread;
        if (state is null) return false;
        if (state.StopRequested) throw new FastThreadStopped();
        return true;
    }
}
