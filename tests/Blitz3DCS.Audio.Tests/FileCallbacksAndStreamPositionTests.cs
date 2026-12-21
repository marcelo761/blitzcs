using Blitz3DCS.Audio.Tests.Fmod375Parity;
using Xunit;
using Xunit.Abstractions;

namespace Blitz3DCS.Audio.Tests;

[Collection(Fmod375Collection.Name)]
public sealed class FileCallbacksAndStreamPositionTests(ITestOutputHelper output)
{
    private sealed class MemoryFileSystem
    {
        private sealed class Entry(byte[] data)
        {
            public readonly byte[] Data = data;
            public int Position;
            public bool Closed;
        }

        private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, Entry> _handles = [];
        private int _nextHandle = 1;

        public int Opens;
        public int Closes;
        public int Reads;
        public int Seeks;
        public int Tells;
        public int LastTell;
        public int OpenHandles => _handles.Values.Count(e => !e.Closed);

        public void Add(string virtualPath, byte[] content) => _files[virtualPath] = content;

        public int Open(string name)
        {
            Opens++;
            if (!_files.TryGetValue(name, out var data)) return 0;
            var handle = _nextHandle++;
            _handles[handle] = new Entry(data);
            return handle;
        }

        public void Close(int handle)
        {
            Closes++;
            if (_handles.TryGetValue(handle, out var entry))
                entry.Closed = true;
        }

        public int Read(Span<byte> buffer, int sizebytes, int handle)
        {
            Reads++;
            if (!_handles.TryGetValue(handle, out var entry) || entry.Closed) return -1;
            var remaining = Math.Max(0, entry.Data.Length - entry.Position);
            var count = Math.Min(Math.Min(sizebytes, buffer.Length), remaining);
            entry.Data.AsSpan(entry.Position, count).CopyTo(buffer);
            entry.Position += count;
            LastTell = entry.Position;
            return count;
        }

        public int Seek(int handle, int pos, int mode)
        {
            Seeks++;
            if (!_handles.TryGetValue(handle, out var entry) || entry.Closed) return -1;
            var target = mode switch
            {
                0 => pos,
                1 => entry.Position + pos,
                2 => entry.Data.Length + pos,
                _ => -1,
            };
            if (target < 0 || target > entry.Data.Length) return -1;
            entry.Position = target;
            LastTell = entry.Position;
            return 0;
        }

        public int Tell(int handle)
        {
            Tells++;
            if (!_handles.TryGetValue(handle, out var entry) || entry.Closed) return -1;
            LastTell = entry.Position;
            return entry.Position;
        }

        public (int Open, int Close, int Read, int Seek, int Tell) Register() => (
            Fmod375.RegisterCallback(new Fmod375FileOpenCallback(Open)),
            Fmod375.RegisterCallback(new Fmod375FileCloseCallback(Close)),
            Fmod375.RegisterCallback(new Fmod375FileReadCallback(Read)),
            Fmod375.RegisterCallback(new Fmod375FileSeekCallback(Seek)),
            Fmod375.RegisterCallback(new Fmod375FileTellCallback(Tell)));
    }

    private static string FixturePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "Fmod375", "fixtures", fileName);

    [Fact]
    public void Custom_file_callbacks_serve_samples_streams_and_modules_from_memory()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var fs = new MemoryFileSystem();
        fs.Add("virtual:/tone.wav", File.ReadAllBytes(FixturePath("tone22k-mono16.wav")));
        fs.Add("virtual:/tone.raw", File.ReadAllBytes(FixturePath("tone.raw")));
        fs.Add("virtual:/tone.ogg", File.ReadAllBytes(FixturePath("tone.ogg")));
        fs.Add("virtual:/tone.mp3", File.ReadAllBytes(FixturePath("tone.mp3")));
        fs.Add("virtual:/song.mod", File.ReadAllBytes(FixturePath("song.mod")));
        var cb = fs.Register();

        try
        {
            Fmod375.FSOUND_File_SetCallbacks(cb.Open, cb.Close, cb.Read, cb.Seek, cb.Tell);
            Assert.Equal(0, Fmod375.FSOUND_GetError());
            Assert.Equal(1, Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSoundNonRealtime));
            Assert.Equal(1, Fmod375.FSOUND_Init(44100, 8, 0));

            // Sample load (WAV)
            var wav = Fmod375.FSOUND_Sample_Load(Fmod375.Free, "virtual:/tone.wav", 0, 0, 0);
            Assert.NotEqual(0, wav);
            Assert.Equal(22050, (int)Fmod375.FSOUND_Sample_GetLength(wav));
            Fmod375.FSOUND_Sample_Free(wav);

            // Raw sample load
            var raw = Fmod375.FSOUND_Sample_Load(Fmod375.Free, "virtual:/tone.raw", (int)(Fmod375.LoadRaw | Fmod375.Bits16), 0, 0);
            Assert.NotEqual(0, raw);
            Assert.Equal(4410, (int)Fmod375.FSOUND_Sample_GetLength(raw));
            Fmod375.FSOUND_Sample_Free(raw);

            // Stream open (OGG and MP3)
            var ogg = Fmod375.FSOUND_Stream_Open("virtual:/tone.ogg", 0, 0, 0);
            Assert.NotEqual(0, ogg);
            Assert.Equal(3694, Fmod375.FSOUND_Stream_GetLength(ogg));
            Assert.Equal(1, Fmod375.FSOUND_Stream_Close(ogg));

            var mp3 = Fmod375.FSOUND_Stream_Open("virtual:/tone.mp3", 0, 0, 0);
            Assert.NotEqual(0, mp3);
            Assert.Equal(5465, Fmod375.FSOUND_Stream_GetLength(mp3));
            Assert.Equal(1, Fmod375.FSOUND_Stream_Close(mp3));

            // Module load (MOD)
            var mod = Fmod375.FMUSIC_LoadSong("virtual:/song.mod");
            Assert.NotEqual(0, mod);
            Assert.Equal(1, Fmod375.FMUSIC_FreeSong(mod));

            // Missing virtual file returns 0 with ErrFileNotFound (9)
            Assert.Equal(0, Fmod375.FSOUND_Sample_Load(Fmod375.Free, "virtual:/missing.wav", 0, 0, 0));
            Assert.Equal(9, Fmod375.FSOUND_GetError());

            Assert.True(fs.Opens >= 6);
            Assert.True(fs.Closes >= 5);
            Assert.True(fs.Reads > 0);
            Assert.True(fs.Seeks > 0);
            Assert.True(fs.Tells > 0);
            Assert.Equal(0, fs.OpenHandles);

            // Resetting callbacks restores the OS filesystem.
            var opensBeforeReset = fs.Opens;
            Fmod375.FSOUND_File_SetCallbacks(0, 0, 0, 0, 0);
            Assert.Equal(0, Fmod375.FSOUND_GetError());
            Assert.Equal(0, Fmod375.FSOUND_Sample_Load(Fmod375.Free, "virtual:/tone.wav", 0, 0, 0));
            Assert.Equal(9, Fmod375.FSOUND_GetError());
            Assert.Equal(opensBeforeReset, fs.Opens);

            var diskWav = Fmod375.FSOUND_Sample_Load(Fmod375.Free, FixturePath("tone22k-mono16.wav"), 0, 0, 0);
            Assert.NotEqual(0, diskWav);
            Assert.Equal(opensBeforeReset, fs.Opens);
            Fmod375.FSOUND_Sample_Free(diskWav);
        }
        finally
        {
            Fmod375.FSOUND_File_SetCallbacks(0, 0, 0, 0, 0);
            Fmod375.FSOUND_Close();
        }
    }

    [Fact]
    public void Partial_file_callbacks_fail_explicitly_on_open()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var fs = new MemoryFileSystem();
        var cb = fs.Register();
        try
        {
            Fmod375.FSOUND_File_SetCallbacks(cb.Open, 0, 0, 0, 0);
            Assert.Equal(1, Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSoundNonRealtime));
            Assert.Equal(1, Fmod375.FSOUND_Init(44100, 8, 0));
            Assert.Equal(0, Fmod375.FSOUND_Stream_Open(FixturePath("tone.ogg"), 0, 0, 0));
            Assert.Equal(14, Fmod375.FSOUND_GetError());
            Assert.Equal(0, Fmod375.FSOUND_Sample_Load(Fmod375.Free, FixturePath("tone22k-mono16.wav"), 0, 0, 0));
            Assert.Equal(14, Fmod375.FSOUND_GetError());
        }
        finally
        {
            Fmod375.FSOUND_File_SetCallbacks(0, 0, 0, 0, 0);
            Fmod375.FSOUND_Close();
        }
    }

    [Theory]
    [InlineData("tone.mp3", 5465)]
    [InlineData("tone.ogg", 3694)]
    public void Compressed_stream_position_matches_exact_file_reader_offset(string fileName, int expectedBytes)
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var fs = new MemoryFileSystem();
        fs.Add("virtual:/" + fileName, File.ReadAllBytes(FixturePath(fileName)));
        var cb = fs.Register();
        try
        {
            Fmod375.FSOUND_File_SetCallbacks(cb.Open, cb.Close, cb.Read, cb.Seek, cb.Tell);
            Assert.Equal(1, Fmod375.FSOUND_SetOutput(Fmod375.OutputNoSoundNonRealtime));
            Assert.Equal(1, Fmod375.FSOUND_Init(44100, 8, 0));

            var stream = Fmod375.FSOUND_Stream_Open("virtual:/" + fileName, 0, 0, 0);
            Assert.NotEqual(0, stream);
            Assert.Equal(expectedBytes, Fmod375.FSOUND_Stream_GetLength(stream));
            var afterOpen = Fmod375.FSOUND_Stream_GetPosition(stream);
            output.WriteLine($"{fileName} after open: GetPosition={afterOpen}, callbackTell={fs.LastTell}");
            Assert.Equal(fs.LastTell, afterOpen);
            Assert.InRange(afterOpen, 0, expectedBytes);

            Assert.NotEqual(-1, Fmod375.FSOUND_Stream_Play(Fmod375.Free, stream));
            Fmod375.FSOUND_Update();
            var afterUpdate = Fmod375.FSOUND_Stream_GetPosition(stream);
            output.WriteLine($"{fileName} after update: GetPosition={afterUpdate}, callbackTell={fs.LastTell}, time={Fmod375.FSOUND_Stream_GetTime(stream)} ms");
            Assert.InRange(afterUpdate, afterOpen, expectedBytes);

            Assert.Equal(1, Fmod375.FSOUND_Stream_SetPosition(stream, 1000));
            Fmod375.FSOUND_Update();
            var afterSeek = Fmod375.FSOUND_Stream_GetPosition(stream);
            var seekTime = Fmod375.FSOUND_Stream_GetTime(stream);
            output.WriteLine($"{fileName} after SetPosition(1000): GetPosition={afterSeek}, callbackTell={fs.LastTell}, time={seekTime} ms");
            Assert.Equal(fs.LastTell, afterSeek);
            Assert.InRange(afterSeek, 0, expectedBytes);

            Assert.Equal(0, Fmod375.FSOUND_Stream_SetPosition(stream, expectedBytes + 10));
            Assert.Equal(14, Fmod375.FSOUND_GetError());

            Assert.Equal(1, Fmod375.FSOUND_Stream_Stop(stream));
            Assert.Equal(1, Fmod375.FSOUND_Stream_SetPosition(stream, 2000));
            Assert.Equal(2000, Fmod375.FSOUND_Stream_GetPosition(stream));
            Assert.Equal(1, Fmod375.FSOUND_Stream_Close(stream));
            Assert.Equal(0, fs.OpenHandles);
        }
        finally
        {
            Fmod375.FSOUND_File_SetCallbacks(0, 0, 0, 0, 0);
            Fmod375.FSOUND_Close();
        }
    }
}
