using System.Runtime.InteropServices;

namespace Blitz3DCS.Audio;

internal static class SndFilePath
{
    private const string Library = "libsndfile.so.1";
    private const int ReadMode = 0x10;

    internal static nint OpenRead(string path, ref NativeAudioInfo info)
    {
        NativeAudioImportResolver.EnsureInstalled();
        // The narrow Windows entry point does not accept UTF-8 filenames in all builds.
        return OperatingSystem.IsWindows()
            ? OpenWindows(path, ReadMode, ref info)
            : OpenUtf8(path, ReadMode, ref info);
    }

    [DllImport(Library, EntryPoint = "sf_wchar_open", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern nint OpenWindows([MarshalAs(UnmanagedType.LPWStr)] string path, int mode, ref NativeAudioInfo info);

    [DllImport(Library, EntryPoint = "sf_open", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern nint OpenUtf8([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode, ref NativeAudioInfo info);
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeAudioInfo
{
    public long Frames;
    public int SampleRate;
    public int Channels;
    public int Format;
    public int Sections;
    public int Seekable;
}
