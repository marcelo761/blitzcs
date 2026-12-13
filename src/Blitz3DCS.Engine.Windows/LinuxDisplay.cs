#if BLITZ_VULKAN
using System.Runtime.InteropServices;
using Blitz3DCS.Windowing;
using Blitz3DCS.Runtime;
using BlitzCS.LegacyRuntime;

namespace Blitz3DCS.Engine.Windows;

internal static class LinuxDisplay
{
    const string SDL = "libSDL3.so.0";
    [DllImport(SDL)] static extern uint SDL_GetPrimaryDisplay();
    [DllImport(SDL)] static extern uint SDL_GetWindowID(nint window);
    [DllImport(SDL)] static extern nint SDL_GetKeyboardFocus();
    [DllImport(SDL)][return: MarshalAs(UnmanagedType.I1)] static extern bool SDL_GetDisplayBounds(uint display, out Rect rect);
    [DllImport(SDL)][return: MarshalAs(UnmanagedType.I1)] static extern bool SDL_SetWindowBordered(nint window, [MarshalAs(UnmanagedType.I1)] bool bordered);
    [DllImport(SDL)][return: MarshalAs(UnmanagedType.I1)] static extern bool SDL_SetWindowPosition(nint window, int x, int y);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int x, y, w, h; }
    static WindowHost Host => ApplicationWindowBootstrap.EnsureApplicationWindow(LegacyGraphics.InitialWindowTitle);
    internal static int Id => (int)SDL_GetWindowID(Host.SdlHandle);
    internal static int Focus() => SDL_GetKeyboardFocus() == Host.SdlHandle ? Id : 0;
    internal static int GetRect(int id, int bank)
    {
        var host = Host;
        int w = host.ClientWidth, h = host.ClientHeight;
        if (id == -1)
        {
            if (!SDL_GetDisplayBounds(SDL_GetPrimaryDisplay(), out var r)) return 0;
            w = r.w; h = r.h;
        }
        else if (id != Id) return 0;
        LegacyBanks.PokeInt(bank, 0, 0); LegacyBanks.PokeInt(bank, 4, 0);
        LegacyBanks.PokeInt(bank, 8, w); LegacyBanks.PokeInt(bank, 12, h);
        return 1;
    }
    internal static int SetStyle(int id, int index, int style)
    {
        if (id != Id || index != -16) throw new NotSupportedException("Expected the SDL application window and GWL_STYLE.");
        if (!SDL_SetWindowBordered(Host.SdlHandle, style >= 0)) throw new InvalidOperationException("SDL window style failed.");
        return 0;
    }
    internal static int Position(int id, int x, int y, int w, int h, int flags)
    {
        if (id != Id) return 0;
        if ((flags & 1) == 0) Host.SetSize(w, h);
        if ((flags & 2) == 0 && !SDL_SetWindowPosition(Host.SdlHandle, x, y)) return 0;
        if ((flags & 64) != 0) Host.Show();
        return 1;
    }
    [DllImport("libblitzvk.so")] static extern int vk_font(string path, int height, int style, uint[] points, [Out] int[] widths, [Out] byte[] pixels, int cell);
    internal static GdiFontAtlas LoadFont(string name, int height, bool bold, bool italic, bool underline)
    {
        string path = LegacyFiles.AssetPath(name);
        if (!File.Exists(path)) path = LegacyFiles.AssetPath("GFX/font/" + (bold ? "courbd" : "cour") + "/Courier New.ttf");
        if (!File.Exists(path)) path = Directory.EnumerateFiles("/usr/share/fonts", "*.ttf", SearchOption.AllDirectories).OrderByDescending(p => p.Contains("Mono")).First();
        int cell = Math.Clamp(height * 2, 16, 256), width = cell * 16;
        var data = new byte[width * width * 4];
        var widths = new int[256];
        var points = Enumerable.Range(0, 256).Select(i => (uint)GdiFontAtlas.Ansi.GetString([(byte)i])[0]).ToArray();
        int line = vk_font(path, Math.Max(height, 1), (bold ? 1 : 0) | (italic ? 2 : 0) | (underline ? 4 : 0), points, widths, data, cell);
        if (line == 0) throw new InvalidOperationException($"SDL_ttf failed to open {path}");
        var glyphs = new GdiFontAtlas.Glyph[256];
        for (int i = 0; i < 256; i++) glyphs[i] = new(i % 16 * cell, i / 16 * cell, widths[i]);
        return new(width, width, line, widths.Max(), data, glyphs);
    }
}
#endif
