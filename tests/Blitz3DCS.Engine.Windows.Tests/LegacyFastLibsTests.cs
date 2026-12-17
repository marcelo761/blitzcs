using System.Runtime.InteropServices;
using System.Text;
using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

[Collection("LegacyGraphics static state")]
public sealed class LegacyFastLibsTests
{
    // Compiled programs pass FunctionPointer__Followup a pointer made exactly like this.
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int IntTarget(int value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate float FloatTarget(float value);

    [Fact]
    public void CreateThread_runs_the_function_behind_a_FunctionPointer_on_another_thread()
    {
        LegacyGraphics.ResetForTests();
        var received = 0;
        var threadId = 0;
        IntTarget target = value => { received = value; threadId = Environment.CurrentManagedThreadId; return 0; };
        var pointer = LegacyGraphics.FunctionPointer__Followup(Marshal.GetFunctionPointerForDelegate(target));

        var thread = LegacyGraphics.CreateThread(pointer, 100);

        Assert.NotEqual(0, thread);
        Assert.Equal(1, LegacyGraphics.WaitThread(thread, 5000));
        Assert.Equal(0, LegacyGraphics.IsThread(thread));
        Assert.Equal(100, received);
        Assert.NotEqual(Environment.CurrentManagedThreadId, threadId);
        Assert.Equal(1, LegacyGraphics.FreeThread(thread));
        Assert.Equal(0, LegacyGraphics.FreeThread(thread));
        Assert.Equal(0, LegacyGraphics.CreateThread(pointer + 1000, 0));
        GC.KeepAlive(target);
    }

    [Fact]
    public void CreateThread_passes_the_value_to_a_float_parameter()
    {
        LegacyGraphics.ResetForTests();
        var received = 0f;
        FloatTarget target = value => { received = value; return 0; };
        var thread = LegacyGraphics.CreateThread(LegacyGraphics.FunctionPointer__Followup(Marshal.GetFunctionPointerForDelegate(target)), 7);
        Assert.Equal(1, LegacyGraphics.WaitThread(thread, 5000));
        Assert.Equal(7f, received);
        GC.KeepAlive(target);
    }

    [Fact]
    public void FreeThread_stops_a_looping_thread_at_its_next_graphics_command()
    {
        LegacyGraphics.ResetForTests();
        var started = new ManualResetEventSlim();
        var commands = 0;
        IntTarget target = _ =>
        {
            started.Set();
            while (true)
            {
                LegacyGraphics.CopyRectStretch(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
                Interlocked.Increment(ref commands);
                Thread.Sleep(1);
            }
        };
        var thread = LegacyGraphics.CreateThread(LegacyGraphics.FunctionPointer__Followup(Marshal.GetFunctionPointerForDelegate(target)), 0);
        Assert.True(started.Wait(5000));

        Assert.Equal(1, LegacyGraphics.FreeThread(thread));

        var stoppedAt = Volatile.Read(ref commands);
        Thread.Sleep(50);
        Assert.Equal(stoppedAt, Volatile.Read(ref commands));
        GC.KeepAlive(target);
    }

    [Fact]
    public void A_failing_thread_reports_the_error_and_the_program_continues()
    {
        LegacyGraphics.ResetForTests();
        IntTarget target = _ => throw new InvalidOperationException("thread failure");
        var error = new StringWriter();
        var previous = Console.Error;
        Console.SetError(error);
        try
        {
            var thread = LegacyGraphics.CreateThread(LegacyGraphics.FunctionPointer__Followup(Marshal.GetFunctionPointerForDelegate(target)), 0);
            Assert.Equal(1, LegacyGraphics.WaitThread(thread, 5000));
        }
        finally { Console.SetError(previous); }
        Assert.Contains("thread failure", error.ToString());
        GC.KeepAlive(target);
    }

    [Fact]
    public void FunctionPointer_without_its_Goto_pattern_explains_how_to_use_it()
    {
        var error = Assert.Throws<NotSupportedException>(() => LegacyGraphics.FunctionPointer());
        Assert.Contains("Goto", error.Message);
    }

    [Fact]
    public void FastExt_reports_the_bridge_version_and_initialises_without_a_DirectX7_device()
    {
        Assert.Equal("1.17", LegacyGraphics.ExtVersion());
        Assert.Equal(1, LegacyGraphics.InitExt_(0, 0, ReadOnlySpan<byte>.Empty));
        Assert.Equal(0, LegacyGraphics.InitPostprocess_(0, 0, 0, 0, 0, 0));
    }

    [D3D11SmokeFact]
    public void FastText_and_FastExt_draw_through_the_runtime()
    {
        var previousScene = LegacyScene.Current;
        LegacyGraphics.ResetForTests();
        LegacyScene.Current = new SceneGraph();
        try
        {
            LegacyGraphics.Graphics3D(160, 96, 0, 2);
            var font = LegacyGraphics.LoadFont_("courier", 16, 0, 0, 0, 0, 2, 1);
            Assert.Equal(0, LegacyGraphics.SetFont_(font));

            // FastText's Unicode mode reads the string's bytes as UTF-8.
            var utf8AsBytes = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("ção"));
            Assert.Equal(LegacyGraphics.StringWidth("ção"), LegacyGraphics.StringWidth_(utf8AsBytes, 1));
            Assert.Equal(LegacyGraphics.StringWidth(utf8AsBytes), LegacyGraphics.StringWidth_(utf8AsBytes, 0));

            // Right and bottom alignment end the text at the given point.
            LegacyGraphics.ClsColor_(0, 0, 0, 255, 1);
            LegacyGraphics.Cls_(1, 1);
            LegacyGraphics.Color(255, 255, 255);
            var width = LegacyGraphics.StringWidth("AB");
            var height = LegacyGraphics.FontHeight_();
            LegacyGraphics.Text_(100, 60, "AB", 2, 2, 0);
            var (left, top, right, bottom) = InkBounds(160, 96);
            Assert.InRange(right, 100 - width, 99);
            Assert.InRange(left, 100 - width, 99);
            Assert.InRange(bottom, 60 - height, 59);
            Assert.InRange(top, 60 - height, 59);

            // TextRect wraps words and returns the height used.
            Assert.Equal(2 * height, LegacyGraphics.TextRect_(0, 0, LegacyGraphics.StringWidth("AB CD") - 1, 96, "AB CD", 1024, 0));

            // SetBuffer_ returns the previous buffer; -1 only reads it.
            var image = LegacyGraphics.CreateImage(2, 2);
            var back = LegacyGraphics.BackBuffer();
            Assert.Equal(back, LegacyGraphics.SetBuffer_(-1));
            Assert.Equal(back, LegacyGraphics.SetBuffer_(LegacyGraphics.ImageBuffer(image)));
            Assert.Equal(LegacyGraphics.ImageBuffer(image), LegacyGraphics.SetBuffer_(back));

            // CopyRectStretch scales a 2x2 image into a 4x4 one.
            LegacyGraphics.LockBuffer(LegacyGraphics.ImageBuffer(image));
            LegacyGraphics.WritePixelFast(0, 0, unchecked((int)0xFFFF0000), LegacyGraphics.ImageBuffer(image));
            LegacyGraphics.WritePixelFast(1, 0, unchecked((int)0xFF00FF00), LegacyGraphics.ImageBuffer(image));
            LegacyGraphics.WritePixelFast(0, 1, unchecked((int)0xFF0000FF), LegacyGraphics.ImageBuffer(image));
            LegacyGraphics.WritePixelFast(1, 1, unchecked((int)0xFFFFFFFF), LegacyGraphics.ImageBuffer(image));
            LegacyGraphics.UnlockBuffer(LegacyGraphics.ImageBuffer(image));
            var large = LegacyGraphics.CreateImage(4, 4);
            LegacyGraphics.CopyRectStretch(0, 0, 2, 2, 0, 0, 4, 4, LegacyGraphics.ImageBuffer(image), LegacyGraphics.ImageBuffer(large));
            var largeBuffer = LegacyGraphics.ImageBuffer(large);
            Assert.Equal(unchecked((int)0xFFFF0000), LegacyGraphics.ReadPixel(1, 1, largeBuffer));
            Assert.Equal(unchecked((int)0xFF00FF00), LegacyGraphics.ReadPixel(3, 0, largeBuffer));
            Assert.Equal(unchecked((int)0xFF0000FF), LegacyGraphics.ReadPixel(0, 3, largeBuffer));
            Assert.Equal(unchecked((int)0xFFFFFFFF), LegacyGraphics.ReadPixel(2, 2, largeBuffer));

            // FastExt blends: bump uses mode 6, and DirectX 7 combinations the runtime lacks are ignored.
            var texture = LegacyGraphics.CreateTexture(4, 4);
            LegacyGraphics.BumpPower(0.03f);
            LegacyGraphics.TextureBlend_(texture, 0x1603);
            LegacyGraphics.TextureBlend_(texture, 0x1002);
            LegacyGraphics.TextureBlend_(texture, 0x0404);
            Assert.Equal(1, LegacyGraphics.Bump_(0));
            Assert.Equal(0, LegacyGraphics.Bump_(-1));
            Assert.Equal(0, LegacyGraphics.FreeTexture_(texture, LegacyGraphics.TextureBuffer(texture)));
            LegacyGraphics.FreeImage(image);
            LegacyGraphics.FreeImage(large);
            Assert.Equal(0, LegacyGraphics.FreeFont_(font));
        }
        finally
        {
            LegacyGraphics.ResetForTests();
            LegacyScene.Current = previousScene;
        }
    }

    private static (int Left, int Top, int Right, int Bottom) InkBounds(int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1;
        LegacyGraphics.LockBuffer();
        try
        {
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                    if ((LegacyGraphics.ReadPixelFast(x, y) & 0xffffff) != 0)
                    {
                        left = Math.Min(left, x); right = Math.Max(right, x);
                        top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    }
        }
        finally { LegacyGraphics.UnlockBuffer(); }
        return (left, top, right, bottom);
    }

    private sealed class D3D11SmokeFactAttribute : FactAttribute
    {
        public D3D11SmokeFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "GDI and D3D11 require Windows.";
            else if (Environment.GetEnvironmentVariable("BLITZCS_RUN_D3D11_SMOKE") != "1")
                Skip = "Set BLITZCS_RUN_D3D11_SMOKE=1 to run the native font/device smoke test.";
        }
    }
}
