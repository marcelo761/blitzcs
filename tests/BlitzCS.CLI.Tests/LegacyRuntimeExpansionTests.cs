using System.Net;
using System.Net.Sockets;
using Blitz3DCS.Runtime;
using Xunit;

namespace BlitzCS.CLI.Tests;

[CollectionDefinition("Working directory", DisableParallelization = true)]
public sealed class WorkingDirectoryCollection { }

[Collection("Working directory")]
public sealed class LegacyRuntimeExpansionTests
{
    [Fact]
    public void Tan_uses_degrees_for_common_angles()
    {
        Assert.Equal(0f, LegacyMath.Tan(0));
        Assert.Equal(1f, LegacyMath.Tan(45), 5);
        Assert.Equal(-1f, LegacyMath.Tan(-45), 5);
        Assert.Equal(0f, LegacyMath.Tan(180), 5);
    }

    [Fact]
    public void Inverse_trigonometric_commands_return_degrees_and_nan_outside_domain()
    {
        Assert.Equal(0f, LegacyMath.ASin(0f));
        Assert.Equal(30f, LegacyMath.ASin(0.5f), 5);
        Assert.Equal(90f, LegacyMath.ASin(1f), 5);
        Assert.Equal(-90f, LegacyMath.ASin(-1f), 5);
        Assert.True(float.IsNaN(LegacyMath.ASin(2f)));
        Assert.True(float.IsNaN(LegacyMath.ASin(-2f)));

        Assert.Equal(0f, LegacyMath.ACos(1f));
        Assert.Equal(60f, LegacyMath.ACos(0.5f), 5);
        Assert.Equal(90f, LegacyMath.ACos(0f), 5);
        Assert.Equal(180f, LegacyMath.ACos(-1f), 5);
        Assert.True(float.IsNaN(LegacyMath.ACos(2f)));
        Assert.True(float.IsNaN(LegacyMath.ACos(-2f)));

        Assert.Equal(0f, LegacyMath.ATan(0f));
        Assert.Equal(45f, LegacyMath.ATan(1f), 5);
        Assert.Equal(-45f, LegacyMath.ATan(-1f), 5);
    }

    [Fact]
    public void Exponential_and_logarithm_commands_match_ieee_float_contract()
    {
        Assert.Equal(1f, LegacyMath.Exp(0f));
        Assert.Equal((float)Math.E, LegacyMath.Exp(1f), 5);
        Assert.Equal((float)(1.0 / Math.E), LegacyMath.Exp(-1f), 5);

        Assert.Equal(0f, LegacyMath.Log(1f));
        Assert.Equal(1f, LegacyMath.Log((float)Math.E), 5);
        Assert.Equal(2.5f, LegacyMath.Log(LegacyMath.Exp(2.5f)), 4);
        Assert.True(float.IsNegativeInfinity(LegacyMath.Log(0f)));
        Assert.True(float.IsNaN(LegacyMath.Log(-1f)));

        Assert.Equal(0f, LegacyMath.Log10(1f));
        Assert.Equal(1f, LegacyMath.Log10(10f), 5);
        Assert.Equal(3f, LegacyMath.Log10(1000f), 5);
        Assert.Equal(-2f, LegacyMath.Log10(0.01f), 5);
        Assert.True(float.IsNegativeInfinity(LegacyMath.Log10(0f)));
        Assert.True(float.IsNaN(LegacyMath.Log10(-1f)));
    }

    [Fact]
    public void ChangeDir_updates_working_directory_with_legacy_paths_and_ignores_invalid_targets()
    {
        var original = Directory.GetCurrentDirectory();
        var directory = TemporaryDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(directory, "MixedCase", "Nested"));
            var file = Path.Combine(directory, "entry.txt");
            File.WriteAllText(file, "data");

            LegacyFiles.ChangeDir(directory);
            Assert.Equal(1, LegacyFiles.FileType("entry.txt"));

            LegacyFiles.ChangeDir(@"mixedcase\NESTED\");
            Assert.EndsWith(@"\MixedCase\Nested\", LegacyFiles.CurrentDir(), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, LegacyFiles.FileType("entry.txt"));

            LegacyFiles.ChangeDir("..\0ignored");
            Assert.EndsWith(@"\MixedCase\", LegacyFiles.CurrentDir(), StringComparison.OrdinalIgnoreCase);

            LegacyFiles.ChangeDir("..");
            Assert.Equal(1, LegacyFiles.FileType("entry.txt"));
            var stable = LegacyFiles.CurrentDir();

            LegacyFiles.ChangeDir("");
            LegacyFiles.ChangeDir("\0ignored");
            LegacyFiles.ChangeDir("missing-directory");
            LegacyFiles.ChangeDir("*");
            LegacyFiles.ChangeDir("entry.txt");
            LegacyFiles.ChangeDir(file);
            Assert.Equal(stable, LegacyFiles.CurrentDir());
        }
        finally
        {
            Directory.SetCurrentDirectory(original);
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void CopyFile_copies_overwrites_resolves_legacy_paths_and_ignores_invalid_paths()
    {
        var directory = TemporaryDirectory();
        try
        {
            var nested = Directory.CreateDirectory(Path.Combine(directory, "MixedCase", "Sub")).FullName;
            var source = Path.Combine(directory, "Source.bin");
            var target = Path.Combine(directory, "copy.bin");
            var payload = new byte[] { 0x00, 0x01, 0x7f, 0x80, 0xfe, 0xff };
            File.WriteAllBytes(source, payload);

            LegacyFiles.CopyFile(source, target);
            Assert.Equal(payload, File.ReadAllBytes(target));

            var updated = new byte[] { 9, 8, 7 };
            File.WriteAllBytes(source, updated);
            LegacyFiles.CopyFile(source, target);
            Assert.Equal(updated, File.ReadAllBytes(target));

            var legacySource = Path.Combine(directory, "SOURCE.BIN").Replace('/', '\\') + "\0ignored";
            var legacyTarget = Path.Combine(directory, "mixedcase", "sub", "copied.bin").Replace('/', '\\') + "\0ignored";
            LegacyFiles.CopyFile(legacySource, legacyTarget);
            Assert.Equal(updated, File.ReadAllBytes(Path.Combine(nested, "copied.bin")));

            LegacyFiles.CopyFile(source, source);
            LegacyFiles.CopyFile(source, Path.Combine(directory, "SOURCE.BIN"));
            Assert.Equal(updated, File.ReadAllBytes(source));

            LegacyFiles.CopyFile(Path.Combine(directory, "missing.bin"), target);
            LegacyFiles.CopyFile(nested, target);
            LegacyFiles.CopyFile(Path.Combine(directory, "*.bin"), Path.Combine(directory, "wild.bin"));
            LegacyFiles.CopyFile(source, nested);
            LegacyFiles.CopyFile(source, Path.Combine(directory, "trailing.bin") + @"\");
            LegacyFiles.CopyFile(source, Path.Combine(directory, "missing-parent", "out.bin"));
            LegacyFiles.CopyFile("", target);
            LegacyFiles.CopyFile(source, "");

            Assert.Equal(updated, File.ReadAllBytes(target));
            Assert.False(File.Exists(Path.Combine(directory, "wild.bin")));
            Assert.False(File.Exists(Path.Combine(directory, "trailing.bin")));
            Assert.False(Directory.Exists(Path.Combine(directory, "missing-parent")));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void CopyStream_stops_at_the_original_end_of_a_shared_file()
    {
        var path = Path.GetTempFileName();
        var source = 0;
        var destination = 0;
        try
        {
            File.WriteAllBytes(path, [1, 2, 3]);
            source = LegacyStreams.OpenFile(path);
            destination = LegacyStreams.OpenFile(path);
            LegacyStreams.CopyStream(source, source, 1);
            Assert.Equal(0, LegacyStreams.FilePos(source));
            LegacyStreams.SeekFile(destination, 3);
            LegacyStreams.CopyStream(source, destination, 1);
            Assert.Equal(6, LegacyStreams.FilePos(destination));
        }
        finally
        {
            if (source != 0) LegacyStreams.CloseFile(source);
            if (destination != 0) LegacyStreams.CloseFile(destination);
            File.Delete(path);
        }
    }

    [Fact]
    public void CopyStream_copies_full_partial_and_empty_files_with_default_and_custom_buffers()
    {
        var directory = TemporaryDirectory();
        var src = 0;
        var dst = 0;
        try
        {
            var largeSource = Path.Combine(directory, "large.bin");
            var largeDest = Path.Combine(directory, "large-copy.bin");
            var payload = new byte[40_000];
            for (var i = 0; i < payload.Length; i++) payload[i] = unchecked((byte)(i * 31 + 7));
            File.WriteAllBytes(largeSource, payload);

            src = LegacyStreams.ReadFile(largeSource);
            dst = LegacyStreams.WriteFile(largeDest);
            LegacyStreams.CopyStream(src, dst);
            Assert.Equal(1, LegacyStreams.Eof(src));
            Assert.Equal(payload.Length, LegacyStreams.FilePos(src));
            Assert.Equal(payload.Length, LegacyStreams.FilePos(dst));
            LegacyStreams.CloseFile(src);
            src = 0;
            LegacyStreams.CloseFile(dst);
            dst = 0;
            Assert.Equal(payload, File.ReadAllBytes(largeDest));

            var partialSource = Path.Combine(directory, "partial.bin");
            var partialDest = Path.Combine(directory, "partial-dest.bin");
            File.WriteAllBytes(partialSource, [0, 1, 2, 3, 4, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19]);
            File.WriteAllBytes(partialDest, [90, 91, 92, 93, 94, 95, 96, 97, 98, 99, 100, 101, 102, 103]);

            src = LegacyStreams.ReadFile(partialSource);
            dst = LegacyStreams.OpenFile(partialDest);
            LegacyStreams.SeekFile(src, 5);
            LegacyStreams.SeekFile(dst, 2);
            LegacyStreams.CopyStream(src, dst, 3);
            Assert.Equal(15, LegacyStreams.FilePos(src));
            Assert.Equal(12, LegacyStreams.FilePos(dst));
            LegacyStreams.CloseFile(src);
            src = 0;
            LegacyStreams.CloseFile(dst);
            dst = 0;
            Assert.Equal(new byte[] { 90, 91, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 102, 103 }, File.ReadAllBytes(partialDest));

            var emptySource = Path.Combine(directory, "empty.bin");
            var emptyDest = Path.Combine(directory, "empty-copy.bin");
            File.WriteAllBytes(emptySource, []);
            src = LegacyStreams.ReadFile(emptySource);
            dst = LegacyStreams.WriteFile(emptyDest);
            LegacyStreams.CopyStream(src, dst);
            LegacyStreams.CloseFile(src);
            src = 0;
            LegacyStreams.CloseFile(dst);
            dst = 0;
            Assert.Empty(File.ReadAllBytes(emptyDest));
        }
        finally
        {
            if (src != 0) LegacyStreams.CloseFile(src);
            if (dst != 0) LegacyStreams.CloseFile(dst);
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void CopyStream_validates_handles_buffer_size_and_stream_directions()
    {
        var directory = TemporaryDirectory();
        var src = 0;
        var dst = 0;
        var readOnlyDest = 0;
        try
        {
            var srcPath = Path.Combine(directory, "src.bin");
            var dstPath = Path.Combine(directory, "dst.bin");
            var roPath = Path.Combine(directory, "ro.bin");
            File.WriteAllBytes(srcPath, [1, 2, 3, 4]);
            File.WriteAllBytes(roPath, [9, 9]);

            src = LegacyStreams.ReadFile(srcPath);
            dst = LegacyStreams.WriteFile(dstPath);
            readOnlyDest = LegacyStreams.ReadFile(roPath);

            Assert.Throws<ArgumentException>(() => LegacyStreams.CopyStream(0, dst));
            Assert.Throws<ArgumentException>(() => LegacyStreams.CopyStream(src, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyStreams.CopyStream(src, dst, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyStreams.CopyStream(src, dst, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => LegacyStreams.CopyStream(src, dst, 1024 * 1024 + 1));

            LegacyStreams.CopyStream(dst, src);
            LegacyStreams.CopyStream(src, readOnlyDest);
            Assert.Equal(0, LegacyStreams.FilePos(src));

            LegacyStreams.CopyStream(src, dst, 1);
            LegacyStreams.SeekFile(src, 0);
            LegacyStreams.CopyStream(src, dst, 1024 * 1024);

            LegacyStreams.CloseFile(src);
            var closed = src;
            src = 0;
            Assert.Throws<ArgumentException>(() => LegacyStreams.CopyStream(closed, dst));

            LegacyStreams.CloseFile(dst);
            dst = 0;
            LegacyStreams.CloseFile(readOnlyDest);
            readOnlyDest = 0;
            Assert.Equal(new byte[] { 1, 2, 3, 4, 1, 2, 3, 4 }, File.ReadAllBytes(dstPath));
            Assert.Equal(new byte[] { 9, 9 }, File.ReadAllBytes(roPath));
        }
        finally
        {
            if (src != 0) LegacyStreams.CloseFile(src);
            if (dst != 0) LegacyStreams.CloseFile(dst);
            if (readOnlyDest != 0) LegacyStreams.CloseFile(readOnlyDest);
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task CopyStream_copies_from_tcp_stream_into_file_stream()
    {
        var directory = TemporaryDirectory();
        var destinationPath = Path.Combine(directory, "tcp.bin");
        var tcp = 0;
        var file = 0;
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var expected = new byte[] { 0x10, 0x20, 0x30, 0x40, 0x50 };
            var server = Task.Run(async () =>
            {
                using var peer = await listener.AcceptTcpClientAsync();
                var network = peer.GetStream();
                await network.WriteAsync(expected.AsMemory(0, 2));
                await network.FlushAsync();
                await network.WriteAsync(expected.AsMemory(2));
                peer.Client.Shutdown(SocketShutdown.Send);
            });

            tcp = LegacyStreams.OpenTCPStream("127.0.0.1", port);
            file = LegacyStreams.WriteFile(destinationPath);
            Assert.NotEqual(0, tcp);
            Assert.NotEqual(0, file);
            LegacyStreams.CopyStream(tcp, file, 2);
            await server.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1, LegacyStreams.Eof(tcp));
            LegacyStreams.CloseTCPStream(tcp);
            tcp = 0;
            LegacyStreams.CloseFile(file);
            file = 0;
            Assert.Equal(expected, File.ReadAllBytes(destinationPath));
        }
        finally
        {
            if (tcp != 0) LegacyStreams.CloseTCPStream(tcp);
            if (file != 0) LegacyStreams.CloseFile(file);
            Directory.Delete(directory, true);
        }
    }

    private static string TemporaryDirectory() => Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "blitz-runtime-expansion-" + Guid.NewGuid().ToString("N"))).FullName;
}
