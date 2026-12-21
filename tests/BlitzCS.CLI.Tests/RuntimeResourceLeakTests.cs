using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Blitz3DCS.Runtime;
using BlitzCS.LegacyRuntime;
using Xunit;
using Xunit.Abstractions;

namespace BlitzCS.CLI.Tests;

[CollectionDefinition("RuntimeResourceLeakTests", DisableParallelization = true)]
public sealed class RuntimeResourceLeakCollection;

/// <summary>
/// Deterministic table-residue, handle-safety, and R6 regression tests for non-graphics/non-audio runtime resources.
/// Also logs process-wide managed heap, native private bytes, and OS handle deltas across repeated create/free cycles.
/// Process-wide ceilings are strictly enforced in RuntimeGraphicsLeakTests, AudioResourceLeakTests, and the 20-minute
/// isolated RuntimeSoak runner (because sibling xUnit collections run Roslyn compilations concurrently in this assembly).
/// </summary>
[Collection("RuntimeResourceLeakTests")]
public sealed class RuntimeResourceLeakTests(ITestOutputHelper output)
{
    private readonly record struct MemorySample(long ManagedBytes, long PrivateBytes, int Handles)
    {
        public static MemorySample Capture()
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            using var proc = Process.GetCurrentProcess();
            proc.Refresh();
            return new(GC.GetTotalMemory(true), proc.PrivateMemorySize64, proc.HandleCount);
        }
    }

    private void LogDeltas(string name, int cycles, MemorySample before, MemorySample after)
    {
        var dManaged = after.ManagedBytes - before.ManagedBytes;
        var dPrivate = after.PrivateBytes - before.PrivateBytes;
        var dHandles = after.Handles - before.Handles;
        output.WriteLine($"{name} ({cycles} cycles): dManaged={dManaged:N0} B, dPrivate={dPrivate:N0} B, dHandles={dHandles}");
    }

    [Fact]
    public void Banks_create_resize_free_cycles_do_not_leak_and_free_is_idempotent()
    {
        using var store = new BankStore();
        for (var i = 0; i < 16; i++)
        {
            var w = store.CreateBank(4096);
            store.ResizeBank(w, 8192);
            store.FreeBank(w);
        }

        var before = MemorySample.Capture();
        const int cycles = 5000;
        var last = 0;
        for (var i = 0; i < cycles; i++)
        {
            var b = store.CreateBank(4096);
            store.PokeInt(b, 0, i);
            store.ResizeBank(b, 8192);
            Assert.Equal(i, store.PeekInt(b, 0));
            store.FreeBank(b);
            last = b;
        }
        var after = MemorySample.Capture();

        Assert.Equal(0, store.LiveBankCount);
        store.FreeBank(0);
        store.FreeBank(last);
        store.FreeBank(999_999);
        Assert.Throws<InvalidOperationException>(() => store.PeekByte(last, 0));
        LogDeltas("Banks", cycles, before, after);
    }

    [Fact]
    public void Files_create_read_close_cycles_do_not_leak()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"blitzcs_leak_files_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "sample.dat");
            void Cycle(int i)
            {
                var w = LegacyStreams.WriteFile(path);
                Assert.NotEqual(0, w);
                LegacyStreams.WriteInt(w, i);
                LegacyStreams.WriteLine(w, "hello");
                LegacyStreams.CloseFile(w);

                var r = LegacyStreams.ReadFile(path);
                Assert.NotEqual(0, r);
                Assert.Equal(i, LegacyStreams.ReadInt(r));
                Assert.Equal("hello", LegacyStreams.ReadLine(r));
                LegacyStreams.CloseFile(r);
            }

            for (var i = 0; i < 10; i++) Cycle(i);
            var openBefore = LegacyStreams.OpenStreamCountForTesting;
            var before = MemorySample.Capture();
            const int cycles = 500;
            for (var i = 0; i < cycles; i++) Cycle(i);
            var after = MemorySample.Capture();

            Assert.Equal(openBefore, LegacyStreams.OpenStreamCountForTesting);
            LegacyStreams.CloseFile(0);
            Assert.Throws<ArgumentException>(() => LegacyStreams.CloseFile(999_999_999));
            LogDeltas("Files", cycles, before, after);
        }
        finally { Directory.Delete(tempDir, recursive: true); }
    }

    [Fact]
    public void Directories_readdir_closedir_cycles_do_not_leak()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"blitzcs_leak_dirs_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "a.txt"), "a");
            void Cycle()
            {
                var d = LegacyStreams.ReadDir(tempDir);
                Assert.NotEqual(0, d);
                var count = 0;
                while (LegacyStreams.NextFile(d).Length != 0) count++;
                Assert.Equal(3, count); // ".", "..", "a.txt"
                LegacyStreams.CloseDir(d);
                LegacyStreams.CloseDir(d); // double-close is a no-op
            }

            for (var i = 0; i < 10; i++) Cycle();
            var openBefore = LegacyStreams.OpenDirectoryCountForTesting;
            var before = MemorySample.Capture();
            const int cycles = 500;
            for (var i = 0; i < cycles; i++) Cycle();
            var after = MemorySample.Capture();

            Assert.Equal(openBefore, LegacyStreams.OpenDirectoryCountForTesting);
            LegacyStreams.CloseDir(0);
            LegacyStreams.CloseDir(999_999_999);
            Assert.Throws<ArgumentException>(() => LegacyStreams.NextFile(999_999_999));
            LogDeltas("Directories", cycles, before, after);
        }
        finally { Directory.Delete(tempDir, recursive: true); }
    }

    [Fact]
    public void Tcp_server_and_stream_cycles_do_not_leak()
    {
        static int FreePort()
        {
            using var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            return ((IPEndPoint)l.LocalEndpoint).Port;
        }

        LegacyStreams.TCPTimeouts(1000, 1000);
        try
        {
            void Cycle(int port)
            {
                var server = LegacyStreams.CreateTCPServer(port);
                Assert.NotEqual(0, server);
                var client = LegacyStreams.OpenTCPStream("127.0.0.1", port);
                Assert.NotEqual(0, client);
                var accepted = LegacyStreams.AcceptTCPStream(server);
                Assert.NotEqual(0, accepted);
                LegacyStreams.WriteInt(client, 77);
                Assert.Equal(77, LegacyStreams.ReadInt(accepted));
                LegacyStreams.CloseTCPStream(client);
                LegacyStreams.CloseTCPStream(accepted);
                LegacyStreams.CloseTCPServer(server);
            }

            var port = FreePort();
            for (var i = 0; i < 5; i++) Cycle(port);
            var streamsBefore = LegacyStreams.OpenStreamCountForTesting;
            var serversBefore = LegacyStreams.OpenServerCountForTesting;
            var before = MemorySample.Capture();
            const int cycles = 150;
            for (var i = 0; i < cycles; i++) Cycle(port);
            var after = MemorySample.Capture();

            Assert.Equal(streamsBefore, LegacyStreams.OpenStreamCountForTesting);
            Assert.Equal(serversBefore, LegacyStreams.OpenServerCountForTesting);
            LegacyStreams.CloseTCPStream(0);
            LegacyStreams.CloseTCPServer(0);
            Assert.Throws<ArgumentException>(() => LegacyStreams.CloseTCPStream(999_999_999));
            LogDeltas("TCP", cycles, before, after);
        }
        finally { LegacyStreams.TCPTimeouts(10_000, 0); }
    }

    [Fact]
    public void Udp_stream_cycles_do_not_leak()
    {
        void Cycle()
        {
            var a = LegacyStreams.CreateUDPStream(0);
            var b = LegacyStreams.CreateUDPStream(0);
            Assert.NotEqual(0, a);
            Assert.NotEqual(0, b);
            LegacyStreams.WriteInt(a, 123);
            LegacyStreams.SendUDPMsg(a, 0x7f000001, LegacyStreams.UDPStreamPort(b));
            LegacyStreams.UDPTimeouts(500);
            Assert.Equal(0x7f000001, LegacyStreams.RecvUDPMsg(b));
            Assert.Equal(123, LegacyStreams.ReadInt(b));
            LegacyStreams.CloseUDPStream(a);
            LegacyStreams.CloseUDPStream(b);
        }

        for (var i = 0; i < 5; i++) Cycle();
        var streamsBefore = LegacyStreams.OpenStreamCountForTesting;
        var before = MemorySample.Capture();
        const int cycles = 200;
        for (var i = 0; i < cycles; i++) Cycle();
        var after = MemorySample.Capture();

        Assert.Equal(streamsBefore, LegacyStreams.OpenStreamCountForTesting);
        LegacyStreams.UDPTimeouts(0);
        LegacyStreams.CloseUDPStream(0);
        Assert.Throws<ArgumentException>(() => LegacyStreams.CloseUDPStream(999_999_999));
        LogDeltas("UDP", cycles, before, after);
    }

    [Fact]
    public void Timers_create_free_cycles_do_not_leak()
    {
        for (var i = 0; i < 10; i++)
        {
            var t = LegacyTimers.CreateTimer(60);
            LegacyTimers.FreeTimer(t);
        }

        var timersBefore = LegacyTimers.LiveTimerCountForTesting;
        var before = MemorySample.Capture();
        const int cycles = 2000;
        for (var i = 0; i < cycles; i++)
        {
            var t = LegacyTimers.CreateTimer(60);
            LegacyTimers.FreeTimer(t);
        }
        var after = MemorySample.Capture();

        Assert.Equal(timersBefore, LegacyTimers.LiveTimerCountForTesting);
        LegacyTimers.FreeTimer(0);
        LegacyTimers.FreeTimer(999_999_999);
        Assert.Throws<ArgumentException>(() => LegacyTimers.WaitTimer(999_999_999));
        LogDeltas("Timers", cycles, before, after);
    }

    [Fact]
    public void Zip_write_read_cycles_do_not_leak_and_corrupt_zip_disposes_stream()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"blitzcs_leak_zip_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var infoBank = LegacyBanks.CreateBank(80);
        var dataBank = LegacyBanks.CreateBank(64);
        var nameBank = LegacyBanks.CreateBank(64);
        var outBank = LegacyBanks.CreateBank(64);
        try
        {
            var zipPath = Path.Combine(tempDir, "archive.zip");
            for (var i = 0; i < 64; i++) LegacyBanks.PokeByte(dataBank, i, i);

            void Cycle()
            {
                var w = LegacyZip.ZlibWapi_ZipOpen(zipPath, 0);
                Assert.NotEqual(0, w);
                Assert.Equal(0, LegacyZip.ZlibWapi_ZipOpenNewFileInZip(w, "item.bin", infoBank, 0, 0, 0, 0, "c", 8, 6));
                Assert.Equal(0, LegacyZip.ZlibWapi_ZipWriteFileInZip(w, dataBank, 64));
                Assert.Equal(0, LegacyZip.ZlibWapi_ZipCloseFileInZip(w));
                Assert.Equal(0, LegacyZip.ZlibWapi_ZipClose(w, "global"));

                var r = LegacyZip.ZlibWapi_UnzOpen(zipPath);
                Assert.NotEqual(0, r);
                Assert.Equal(0, LegacyZip.ZlibWapi_UnzGoToFirstFile(r));
                Assert.Equal(0, LegacyZip.ZlibWapi_UnzGetCurrentFileInfo(r, infoBank, nameBank, 64, 0, 0, 0, 0));
                Assert.Equal(0, LegacyZip.ZlibWapi_UnzOpenCurrentFile(r));
                Assert.Equal(64, LegacyZip.ZlibWapi_UnzReadCurrentFile(r, outBank, 64));
                Assert.Equal(0, LegacyZip.ZlibWapi_UnzCloseCurrentFile(r));
                Assert.Equal(0, LegacyZip.ZlibWapi_UnzClose(r));
            }

            for (var i = 0; i < 5; i++) Cycle();
            var archivesBefore = LegacyZip.OpenArchiveCountForTesting;
            var writersBefore = LegacyZip.OpenWriterCountForTesting;
            var before = MemorySample.Capture();
            const int cycles = 200;
            for (var i = 0; i < cycles; i++) Cycle();
            var after = MemorySample.Capture();
            Assert.Equal(archivesBefore, LegacyZip.OpenArchiveCountForTesting);
            Assert.Equal(writersBefore, LegacyZip.OpenWriterCountForTesting);
            LogDeltas("ZIP", cycles, before, after);

            // R6 regression: corrupt archive must return 0 AND dispose its FileStream so deletion succeeds.
            var corruptPath = Path.Combine(tempDir, "corrupt.zip");
            File.WriteAllBytes(corruptPath, [0xde, 0xad, 0xbe, 0xef, 0x01, 0x02]);
            Assert.Equal(0, LegacyZip.ZlibWapi_UnzOpen(corruptPath));
            File.Delete(corruptPath);
            Assert.False(File.Exists(corruptPath));

            // R6 regression: ZipOpen uses LegacyFiles.ResolveOutput, rejecting trailing slash and truncating at NUL.
            Assert.Equal(0, LegacyZip.ZlibWapi_ZipOpen(zipPath + "\\", 0));
        }
        finally
        {
            LegacyBanks.FreeBank(infoBank);
            LegacyBanks.FreeBank(dataBank);
            LegacyBanks.FreeBank(nameBank);
            LegacyBanks.FreeBank(outBank);
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Zip_tail_eocd_reader_handles_archives_larger_than_64kb()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"blitzcs_zip_big_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var infoBank = LegacyBanks.CreateBank(80);
        var nameBank = LegacyBanks.CreateBank(64);
        var commentBank = LegacyBanks.CreateBank(64);
        try
        {
            var zipPath = Path.Combine(tempDir, "big.zip");
            using (var fs = File.Create(zipPath))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("payload.bin", CompressionLevel.NoCompression);
                using var s = entry.Open();
                var data = new byte[128 * 1024];
                for (var i = 0; i < data.Length; i++) data[i] = (byte)(i * 31);
                s.Write(data);
            }
            Assert.True(new FileInfo(zipPath).Length > 128 * 1024);

            var r = LegacyZip.ZlibWapi_UnzOpen(zipPath);
            Assert.NotEqual(0, r);
            try
            {
                Assert.Equal(0, LegacyZip.ZlibWapi_UnzGetGlobalInfo(r, infoBank));
                Assert.Equal(1, LegacyBanks.PeekInt(infoBank, 0));
                Assert.Equal(0, LegacyZip.ZlibWapi_UnzGoToFirstFile(r));
                Assert.Equal(0, LegacyZip.ZlibWapi_UnzGetCurrentFileInfo(r, infoBank, nameBank, 64, 0, 0, commentBank, 64));
                Assert.Equal(0, LegacyBanks.PeekInt(infoBank, 12)); // stored = method 0
                Assert.Equal(128 * 1024, LegacyBanks.PeekInt(infoBank, 28));
            }
            finally { LegacyZip.ZlibWapi_UnzClose(r); }
        }
        finally
        {
            LegacyBanks.FreeBank(infoBank);
            LegacyBanks.FreeBank(nameBank);
            LegacyBanks.FreeBank(commentBank);
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FindLanSessions_handles_zero_and_tiny_timeouts_without_throwing()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();

        Assert.Empty(NetSession.FindLanSessions(port, TimeSpan.Zero));
        Assert.Empty(NetSession.FindLanSessions(port, TimeSpan.FromMilliseconds(1)));
        Assert.Empty(NetSession.FindLanSessions(port, TimeSpan.FromMilliseconds(20)));
    }

    [Fact]
    public void BankStore_WithFullPointer_borrows_current_size_atomically()
    {
        using var store = new BankStore();
        var bank = store.CreateBank(16);
        try
        {
            store.PokeInt(bank, 12, 0x12345678);
            var (size, tail) = store.WithFullPointer(bank, (ptr, len) =>
            {
                Assert.Throws<InvalidOperationException>(() => store.ResizeBank(bank, 32));
                Assert.Throws<InvalidOperationException>(() => store.FreeBank(bank));
                return (len, Marshal.ReadInt32(ptr, 12));
            }, alignment: 4);
            Assert.Equal(16, size);
            Assert.Equal(0x12345678, tail);
        }
        finally { store.FreeBank(bank); }
    }

    [Fact]
    public void CallDll_caches_libraries_case_insensitively_on_windows()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(-1, LegacyBanks.CallDLL("kernel32.dll", "MulDiv"));
        Assert.Equal(-1, LegacyBanks.CallDLL("KERNEL32.DLL", "MulDiv"));
    }
}
