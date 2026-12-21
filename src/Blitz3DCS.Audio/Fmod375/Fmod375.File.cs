using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Blitz3DCS.Audio.Fmod;
using static Blitz3DCS.Audio.Fmod.FmodCore;

namespace Blitz3DCS.Audio;

/// <summary>Opens a file for <see cref="Fmod375.FSOUND_File_SetCallbacks"/>; returns a nonzero handle or 0 on failure.</summary>
public delegate int Fmod375FileOpenCallback(string name);

/// <summary>Closes a handle returned by <see cref="Fmod375FileOpenCallback"/>.</summary>
public delegate void Fmod375FileCloseCallback(int handle);

/// <summary>Reads up to <paramref name="sizebytes"/> bytes into <paramref name="buffer"/>; returns bytes read.</summary>
public delegate int Fmod375FileReadCallback(Span<byte> buffer, int sizebytes, int handle);

/// <summary>Seeks using C origins (0 = SEEK_SET, 1 = SEEK_CUR, 2 = SEEK_END); returns 0 on success.</summary>
public delegate int Fmod375FileSeekCallback(int handle, int pos, int mode);

/// <summary>Returns the current byte offset of <paramref name="handle"/>.</summary>
public delegate int Fmod375FileTellCallback(int handle);

public static unsafe partial class Fmod375
{
    private const int SeekSet = 0, SeekCur = 1, SeekEnd = 2;

    private static int _fileOpenCallback;
    private static int _fileCloseCallback;
    private static int _fileReadCallback;
    private static int _fileSeekCallback;
    private static int _fileTellCallback;

    internal sealed class FileCallbackSet(
        Fmod375FileOpenCallback? open,
        Fmod375FileCloseCallback? close,
        Fmod375FileReadCallback? read,
        Fmod375FileSeekCallback? seek,
        Fmod375FileTellCallback? tell,
        bool invalid = false)
    {
        public readonly Fmod375FileOpenCallback? Open = open;
        public readonly Fmod375FileCloseCallback? Close = close;
        public readonly Fmod375FileReadCallback? Read = read;
        public readonly Fmod375FileSeekCallback? Seek = seek;
        public readonly Fmod375FileTellCallback? Tell = tell;
        public readonly bool Invalid = invalid;
        public bool IsCustom => Open is not null && Close is not null && Read is not null && Seek is not null && Tell is not null;
    }

    internal sealed class FileTrackingState(FileCallbackSet? callbacks, int fileOffset, int lengthLimit)
    {
        public readonly FileCallbackSet? Callbacks = callbacks;
        public readonly int FileOffset = Math.Max(fileOffset, 0);
        public readonly int LengthLimit = lengthLimit;
        private long _bytePosition;
        private long _fileLength;
        public long BytePosition => Interlocked.Read(ref _bytePosition);
        public long FileLength => Interlocked.Read(ref _fileLength);
        internal void SetBytePosition(long value) => Interlocked.Exchange(ref _bytePosition, Math.Max(0, value));
        internal void SetFileLength(long value) => Interlocked.Exchange(ref _fileLength, Math.Max(0, value));
        public GCHandle Self;

        public void Release()
        {
            if (Self.IsAllocated) Self.Free();
        }
    }

    private sealed class OpenFileHandle
    {
        public FileTrackingState Tracker = null!;
        public int UserHandle;
        public FileStream? NativeStream;
        public long Position;
        public long Size;
    }

    public static void FSOUND_File_SetCallbacks(int useropen, int userclose, int userread, int userseek, int usertell)
    {
        lock (Gate)
        {
            _fileOpenCallback = useropen;
            _fileCloseCallback = userclose;
            _fileReadCallback = userread;
            _fileSeekCallback = userseek;
            _fileTellCallback = usertell;
            _error = ErrNone;
        }
    }

    private static FileCallbackSet? SnapshotFileCallbacks()
    {
        if (_fileOpenCallback == 0 && _fileCloseCallback == 0 && _fileReadCallback == 0 && _fileSeekCallback == 0 && _fileTellCallback == 0)
            return null;
        var open = Callback<Fmod375FileOpenCallback>(_fileOpenCallback);
        var close = Callback<Fmod375FileCloseCallback>(_fileCloseCallback);
        var read = Callback<Fmod375FileReadCallback>(_fileReadCallback);
        var seek = Callback<Fmod375FileSeekCallback>(_fileSeekCallback);
        var tell = Callback<Fmod375FileTellCallback>(_fileTellCallback);
        if (open is null || close is null || read is null || seek is null || tell is null)
            return new FileCallbackSet(null, null, null, null, null, invalid: true);
        return new FileCallbackSet(open, close, read, seek, tell);
    }

    /// <summary>Reads an entire file (or slice) through active custom file callbacks, or returns false if none are set.</summary>
    private static bool TryReadAllBytesWithCallbacks(string path, int offset, int length, out byte[] data, out int errorCode)
    {
        data = [];
        errorCode = ErrNone;
        var callbacks = SnapshotFileCallbacks();
        if (callbacks is null) return false;
        if (callbacks.Invalid || !callbacks.IsCustom)
        {
            errorCode = ErrInvalidParam;
            return true;
        }
        var handle = callbacks.Open!(path);
        if (handle == 0)
        {
            errorCode = ErrFileNotFound;
            return true;
        }
        try
        {
            if (callbacks.Seek!(handle, 0, SeekEnd) != 0)
            {
                errorCode = ErrFileBad;
                return true;
            }
            var total = callbacks.Tell!(handle);
            if (total < 0)
            {
                errorCode = ErrFileBad;
                return true;
            }
            var start = Math.Clamp(offset, 0, total);
            var remaining = total - start;
            var count = length > 0 ? Math.Min(remaining, length) : remaining;
            if (callbacks.Seek(handle, start, SeekSet) != 0)
            {
                errorCode = ErrFileBad;
                return true;
            }
            var buffer = new byte[count];
            var written = 0;
            while (written < count)
            {
                var got = callbacks.Read!(buffer.AsSpan(written, count - written), count - written, handle);
                if (got <= 0) break;
                written += got;
            }
            data = written == count ? buffer : buffer[..written];
            return true;
        }
        finally
        {
            callbacks.Close!(handle);
        }
    }

    private static FileTrackingState AttachFileCallbacks(ref CreateSoundExInfo info, FileCallbackSet? callbacks, int fileOffset, int lengthLimit)
    {
        var tracker = new FileTrackingState(callbacks, fileOffset, lengthLimit);
        tracker.Self = GCHandle.Alloc(tracker);
        info.fileuseropen = (nint)(delegate* unmanaged[Stdcall]<byte*, uint*, nint*, nint, int>)&FileUserOpen;
        info.fileuserclose = (nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&FileUserClose;
        info.fileuserread = (nint)(delegate* unmanaged[Stdcall]<nint, void*, uint, uint*, nint, int>)&FileUserRead;
        info.fileuserseek = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, int>)&FileUserSeek;
        info.fileuserdata = GCHandle.ToIntPtr(tracker.Self);
        return tracker;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FileUserOpen(byte* name, uint* filesize, nint* handle, nint userdata)
    {
        if (userdata == 0 || GCHandle.FromIntPtr(userdata).Target is not FileTrackingState tracker)
            return FmodCore.ErrFileNotFound;
        var path = Text(name);
        if (string.IsNullOrEmpty(path)) return FmodCore.ErrFileNotFound;

        try
        {
            var openHandle = new OpenFileHandle { Tracker = tracker };
            long totalSize;
            if (tracker.Callbacks is { IsCustom: true } cb)
            {
                var uh = cb.Open!(path);
                if (uh == 0) return FmodCore.ErrFileNotFound;
                if (cb.Seek!(uh, 0, SeekEnd) != 0) { cb.Close!(uh); return FmodCore.ErrFileBad; }
                totalSize = cb.Tell!(uh);
                if (totalSize < 0) { cb.Close!(uh); return FmodCore.ErrFileBad; }
                if (cb.Seek(uh, 0, SeekSet) != 0) { cb.Close!(uh); return FmodCore.ErrFileBad; }
                openHandle.UserHandle = uh;
            }
            else
            {
                if (!File.Exists(path)) return FmodCore.ErrFileNotFound;
                var stream = File.OpenRead(path);
                totalSize = stream.Length;
                openHandle.NativeStream = stream;
            }

            openHandle.Size = totalSize;
            openHandle.Position = 0;
            tracker.SetFileLength(totalSize);
            tracker.SetBytePosition(0);
            *filesize = (uint)Math.Min(totalSize, uint.MaxValue);
            *handle = GCHandle.ToIntPtr(GCHandle.Alloc(openHandle));
            return OK;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return FmodCore.ErrFileNotFound;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FileUserClose(nint handle, nint userdata)
    {
        if (handle == 0) return OK;
        var gc = GCHandle.FromIntPtr(handle);
        if (gc.Target is OpenFileHandle open)
        {
            try
            {
                if (open.Tracker.Callbacks is { IsCustom: true } cb && open.UserHandle != 0)
                    cb.Close!(open.UserHandle);
                else
                    open.NativeStream?.Dispose();
            }
            finally
            {
                open.NativeStream = null;
                open.UserHandle = 0;
                gc.Free();
            }
        }
        else
        {
            gc.Free();
        }
        return OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FileUserRead(nint handle, void* buffer, uint sizebytes, uint* bytesread, nint userdata)
    {
        *bytesread = 0;
        if (handle == 0 || GCHandle.FromIntPtr(handle).Target is not OpenFileHandle open)
            return FmodCore.ErrFileBad;
        try
        {
            var span = new Span<byte>(buffer, checked((int)sizebytes));
            int read;
            if (open.Tracker.Callbacks is { IsCustom: true } cb)
            {
                read = cb.Read!(span, (int)sizebytes, open.UserHandle);
                if (read < 0) return FmodCore.ErrFileBad;
                var tell = cb.Tell!(open.UserHandle);
                open.Position = tell >= 0 ? tell : open.Position + read;
            }
            else if (open.NativeStream is { } stream)
            {
                read = stream.Read(span);
                open.Position = stream.Position;
            }
            else
            {
                return FmodCore.ErrFileBad;
            }

            open.Tracker.SetBytePosition(open.Position);
            *bytesread = (uint)read;
            return read < (int)sizebytes ? FmodCore.ErrFileEof : OK;
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or OverflowException)
        {
            return FmodCore.ErrFileBad;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FileUserSeek(nint handle, uint pos, nint userdata)
    {
        if (handle == 0 || GCHandle.FromIntPtr(handle).Target is not OpenFileHandle open)
            return FmodCore.ErrFileBad;
        try
        {
            if (open.Tracker.Callbacks is { IsCustom: true } cb)
            {
                if (cb.Seek!(open.UserHandle, unchecked((int)pos), SeekSet) != 0)
                    return FmodCore.ErrFileCouldNotSeek;
                var tell = cb.Tell!(open.UserHandle);
                open.Position = tell >= 0 ? tell : pos;
            }
            else if (open.NativeStream is { } stream)
            {
                stream.Seek(pos, SeekOrigin.Begin);
                open.Position = stream.Position;
            }
            else
            {
                return FmodCore.ErrFileBad;
            }

            open.Tracker.SetBytePosition(open.Position);
            return OK;
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            return FmodCore.ErrFileCouldNotSeek;
        }
    }
}
