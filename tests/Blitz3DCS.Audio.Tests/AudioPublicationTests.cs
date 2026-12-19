using System.Diagnostics;
using Blitz3DCS.Audio.Tests.Fmod375Parity;
using BlitzCS.CLI;
using BlitzCS.Compiler;
using Xunit;

namespace Blitz3DCS.Audio.Tests;

[Collection(Fmod375Collection.Name)]
public sealed class AudioPublicationTests
{
    [Fact]
    public async Task BasicAssemblyCallsPublishedFmod375Runtime()
    {
        if (!ParityTests.FmodCoreAvailable()) return;
        var directory = Path.Combine(Path.GetTempPath(), "blitzcs-audio-publish-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var registry = new ExternalFunctionRegistry([
                new ExternalFunction("FSOUND_SetOutput", typeof(Fmod375).GetMethod(nameof(Fmod375.FSOUND_SetOutput))!),
                new ExternalFunction("FSOUND_Init", typeof(Fmod375).GetMethod(nameof(Fmod375.FSOUND_Init))!),
                new ExternalFunction("FSOUND_GetVersion", typeof(Fmod375).GetMethod(nameof(Fmod375.FSOUND_GetVersion))!),
                new ExternalFunction("FSOUND_Close", typeof(Fmod375).GetMethod(nameof(Fmod375.FSOUND_Close))!)
            ]);
            var source = """
                Global outOk%, initialized%
                outOk%=FSOUND_SetOutput(0)
                initialized%=FSOUND_Init(44100,64,0)
                Print outOk%
                Print initialized%
                Print FSOUND_GetVersion()
                FSOUND_Close()
                """;
            var code = BasicCompiler.Compile(source, Path.Combine(directory, "audio.bb"), registry);
            Assert.Contains("@Blitz3DCS.@Audio.@Fmod375.@FSOUND_Init", code);
            var output = Path.Combine(directory, "audio.dll");
            var nativeLibrary = AudioTestRuntimeHelper.ResolveFmodRuntimePath();
            DotNetEmitter.Emit(code, output, null, registry.ReferencePaths, [nativeLibrary]);
            Assert.True(File.Exists(Path.Combine(directory, AudioTestRuntimeHelper.ExpectedFmodFileName)));
            Assert.True(File.Exists(Path.Combine(directory, "Blitz3DCS.Audio.dll")));
            var start = AudioTestRuntimeHelper.CreateProgramStartInfo(output, directory);
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { process.Kill(true); throw; }
            Assert.Equal(0, process.ExitCode);
            Assert.Equal("1\n1\n3.75\n", (await stdout).Replace("\r\n", "\n"));
            Assert.Equal("", await stderr);
        }
        finally { Directory.Delete(directory, true); }
    }
}
