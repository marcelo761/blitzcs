using System.Text.Json;
using BlitzCS.CLI;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class RuntimeCatalogSelectorTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "blitzcs-runtime-catalog-" + Guid.NewGuid());

    public RuntimeCatalogSelectorTests() => Directory.CreateDirectory(directory);

    [Theory]
    [InlineData("win-x86", "Win32")]
    [InlineData("linux-x86", "Linux32")]
    [InlineData("windows", "Win64")]
    [InlineData("linux", "Linux64")]
    public void SelectsCanonicalRuntimeTargetAndTracksManifestAndLeaf(string alias, string canonical)
    {
        var root = Path.Combine(directory, "runtime.json");
        var leaf = Path.Combine(directory, canonical.ToLowerInvariant() + ".json");
        var dependency = Path.Combine(directory, canonical.ToLowerInvariant() + ".so");
        File.WriteAllBytes(dependency, []);
        File.WriteAllText(leaf, JsonSerializer.Serialize(new { functions = Array.Empty<object>(), nativeLibraries = new[] { Path.GetFileName(dependency) } }));
        File.WriteAllText(root, JsonSerializer.Serialize(new { runtimeTargets = new Dictionary<string, string> { [canonical] = Path.GetFileName(leaf) } }));

        using var result = ExternalCatalog.Load(root, alias);

        Assert.Equal(Path.GetFullPath(dependency), Assert.Single(result.NativeLibraries));
        Assert.Equal(new[] { Path.GetFullPath(root), Path.GetFullPath(leaf) }, result.CatalogInputs);
    }

    [Fact]
    public void MissingTargetHasNoFallbackAndDefaultIsWin64()
    {
        var root = Path.Combine(directory, "runtime.json");
        var win64 = Path.Combine(directory, "win64.json");
        File.WriteAllText(win64, "{\"functions\":[]}");
        File.WriteAllText(root, "{\"runtimeTargets\":{\"Win64\":\"win64.json\"}}");

        using var defaultResult = ExternalCatalog.Load(root);
        Assert.Equal(new[] { Path.GetFullPath(root), Path.GetFullPath(win64) }, defaultResult.CatalogInputs);

        var error = Assert.Throws<ArgumentException>(() => ExternalCatalog.Load(root, "Linux64"));
        Assert.Contains("Linux64", error.Message);
        Assert.Contains("no runtime catalog", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LegacyCatalogRemainsLeafAndIsTrackedAsSingleInput()
    {
        var leaf = Path.Combine(directory, "legacy.json");
        File.WriteAllText(leaf, "{\"functions\":[]}");

        using var result = ExternalCatalog.Load(leaf, "Win64");

        Assert.Equal(new[] { Path.GetFullPath(leaf) }, result.CatalogInputs);
    }

    [Theory]
    [InlineData("{\"runtimeTargets\":[]}", "must be an object")]
    [InlineData("{\"runtimeTargets\":{\"Win64\":42}}", "non-empty catalog path string")]
    [InlineData("{\"functions\":[],\"runtimeTargets\":{\"Win64\":\"leaf.json\"}}", "cannot mix")]
    public void InvalidManifestShapeAndMixedCatalogFieldsAreRejected(string json, string expectedMessage)
    {
        var manifest = Path.Combine(directory, "runtime.json");
        File.WriteAllText(manifest, json);

        var error = Assert.Throws<ArgumentException>(() => ExternalCatalog.Load(manifest));

        Assert.Contains(expectedMessage, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NestedManifestResolvesRelativeToEachManifestAndDetectsCycles()
    {
        var subdirectory = Directory.CreateDirectory(Path.Combine(directory, "nested")).FullName;
        var root = Path.Combine(directory, "runtime.json");
        var nested = Path.Combine(subdirectory, "runtime.json");
        var leaf = Path.Combine(subdirectory, "leaf.json");
        File.WriteAllText(leaf, "{\"functions\":[]}");
        File.WriteAllText(nested, "{\"runtimeTargets\":{\"Win64\":\"leaf.json\"}}");
        File.WriteAllText(root, "{\"runtimeTargets\":{\"Win64\":\"nested/runtime.json\"}}");

        using var result = ExternalCatalog.Load(root);
        Assert.Equal(new[] { Path.GetFullPath(root), Path.GetFullPath(nested), Path.GetFullPath(leaf) }, result.CatalogInputs);

        File.WriteAllText(nested, "{\"runtimeTargets\":{\"Win64\":\"../runtime.json\"}}");
        var error = Assert.Throws<ArgumentException>(() => ExternalCatalog.Load(root));
        Assert.Contains("cycle", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("check-semantics")]
    [InlineData("audit-dependencies")]
    public void AnalysisUsesSameTargetAsBuild(string command)
    {
        var manifest = Path.Combine(directory, "runtime.json");
        var source = Path.Combine(directory, "probe.bb");
        File.WriteAllText(source, "Global n% = 1");
        File.WriteAllText(manifest, """{"runtimeTargets":{"Linux64":"linux.json"}}""");
        File.WriteAllText(Path.Combine(directory, "linux.json"), """{"functions":[]}""");
        var error = new StringWriter();
        var result = CliApplication.Run([command, source, "--target", "linux-x64", "--externals", manifest],
            TextWriter.Null, error);
        Assert.True(result == 0, error.ToString());
    }

    [Fact]
    public void BundledCatalogIsScopedToInstallationAndRequestedTarget()
    {
        var runtime = Directory.CreateDirectory(Path.Combine(directory, "runtime")).FullName;
        var leaf = Path.Combine(runtime, "Linux64.json");
        File.WriteAllText(leaf, """{"functions":[]}""");
        Assert.Equal(leaf, RuntimeCatalogSelector.FindBundled(directory, "linux-x64"));
        Assert.Null(RuntimeCatalogSelector.FindBundled(directory, null));
        Assert.Null(RuntimeCatalogSelector.FindBundled(directory, "linux-x86"));
        Assert.Null(RuntimeCatalogSelector.FindBundled(runtime, "Linux64"));
    }

    [Fact]
    public void GeneratedWindowsRuntimeCatalogUsesRelativePathsAndLoadsViaManifest()
    {
        var repository = FindRepository();
        if (repository is null) return;
        var catalogDir = Path.Combine(repository, "artifacts", "windows-runtime-catalog");
        var manifest = Path.Combine(catalogDir, "runtime.json");
        if (!File.Exists(manifest)) return;

        foreach (var leafName in new[] { "Win64.json", "Win32.json", "Win64.scpcb.json", "Win32.scpcb.json" })
        {
            var leafPath = Path.Combine(catalogDir, leafName);
            Assert.True(File.Exists(leafPath), $"Expected generated catalog '{leafPath}' to exist.");
            using var doc = JsonDocument.Parse(File.ReadAllText(leafPath));
            foreach (var fn in doc.RootElement.GetProperty("functions").EnumerateArray())
            {
                var asm = fn.GetProperty("assembly").GetString()!;
                Assert.False(Path.IsPathRooted(asm), $"Assembly path in {leafName} must be relative: {asm}");
                Assert.DoesNotContain(':', asm);
                Assert.DoesNotContain('\\', asm);
            }
            foreach (var lib in doc.RootElement.GetProperty("nativeLibraries").EnumerateArray())
            {
                var path = lib.GetString()!;
                Assert.False(Path.IsPathRooted(path), $"Native library path in {leafName} must be relative: {path}");
                Assert.DoesNotContain(':', path);
                Assert.DoesNotContain('\\', path);
            }
        }

        foreach (var target in new[] { "Win64", "Win32" })
        {
            using var loaded = ExternalCatalog.Load(manifest, target);
            Assert.Contains(loaded.Functions.Functions, f => f.Name.Equals("graphics3d", StringComparison.OrdinalIgnoreCase));
            Assert.NotEmpty(loaded.NativeLibraries);
            foreach (var native in loaded.NativeLibraries)
                Assert.True(File.Exists(native), $"Resolved native library for {target} does not exist: {native}");
        }
    }

    private static string? FindRepository()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "BlitzCS.slnx"))) return dir.FullName;
        return null;
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
