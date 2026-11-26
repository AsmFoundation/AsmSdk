using System.Text.Json;
using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmAddNativeAssetsToDepsFile, which lists an app's asm libraries in its deps.json so the .NET
/// host finds the right one, mirroring dotnet/sdk's GivenADependencyContextBuilder and
/// GivenAGenerateDepsFile... tests (Microsoft.NET.Build.Tasks.Tests): a deps.json in, the task,
/// the deps.json out.
/// </summary>
/// <remarks>
/// End to end, NativeLayoutTests runs the apps these files serve; here the file's two shapes
/// (portable, RID-specific) are checked entry by entry, with the unreadable and foreign files
/// (ASM0042) no build produces.
/// </remarks>
public sealed class GivenAnAsmAddNativeAssetsToDepsFile : IDisposable
{
    /// <summary>The deps.json of a portable app, as the .NET SDK writes it (trimmed to what the task reads).</summary>
    private const string PortableDeps = """
        {
          "runtimeTarget": { "name": ".NETCoreApp,Version=v10.0", "signature": "" },
          "compilationOptions": {},
          "targets": {
            ".NETCoreApp,Version=v10.0": {
              "App/1.0.0": { "runtime": { "App.dll": {} } }
            }
          },
          "libraries": {
            "App/1.0.0": { "type": "project", "serviceable": false, "sha512": "" }
          }
        }
        """;

    /// <summary>The folder of this test's deps.json.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>With no native assets the task has nothing to do: it does not even read the file.</summary>
    [Fact]
    public void It_leaves_the_deps_file_alone_without_native_assets()
    {
        var task = new AsmAddNativeAssetsToDepsFile { BuildEngine = _engine, DepsFilePath = _folder.File("missing.deps.json"), NativeAssets = [] };

        Assert.True(task.Execute());
        Assert.Empty(_engine.Errors);
        Assert.False(File.Exists(task.DepsFilePath));
    }

    /// <summary>
    /// A portable app lists each RID's build as a runtime target of the library's own entry (with
    /// its RID and asset type), the library as a project, and the app as depending on it.
    /// </summary>
    [Fact]
    public void It_lists_each_rid_build_as_a_runtime_target_of_a_portable_app()
    {
        string deps = _folder.Write("App.deps.json", PortableDeps);

        Assert.True(Run(deps,
            Asset("everywhere", "1.0.0", "runtimes/linux-x64/native/libeverywhere.so", "linux-x64"),
            Asset("everywhere", "1.0.0", "runtimes/win-x64/native/everywhere.dll", "win-x64")));

        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(deps));
        JsonElement target = json.RootElement.GetProperty("targets").GetProperty(".NETCoreApp,Version=v10.0");
        JsonElement runtimeTargets = target.GetProperty("everywhere/1.0.0").GetProperty("runtimeTargets");
        Assert.Equal("linux-x64", runtimeTargets.GetProperty("runtimes/linux-x64/native/libeverywhere.so").GetProperty("rid").GetString());
        Assert.Equal("native", runtimeTargets.GetProperty("runtimes/win-x64/native/everywhere.dll").GetProperty("assetType").GetString());
        Assert.Equal("1.0.0", target.GetProperty("App/1.0.0").GetProperty("dependencies").GetProperty("everywhere").GetString());
        Assert.Equal("project", json.RootElement.GetProperty("libraries").GetProperty("everywhere/1.0.0").GetProperty("type").GetString());
    }

    /// <summary>
    /// A RID-specific app (".NETCoreApp,Version=v10.0/linux-x64") lists the library's file as a
    /// native asset, without a RID or an asset type: the host takes it as it is.
    /// </summary>
    [Fact]
    public void It_lists_the_library_as_a_native_asset_of_a_rid_specific_app()
    {
        string deps = _folder.Write("App.deps.json", PortableDeps.Replace("v10.0\", \"signature", "v10.0/linux-x64\", \"signature", StringComparison.Ordinal)
            .Replace("\".NETCoreApp,Version=v10.0\": {", "\".NETCoreApp,Version=v10.0/linux-x64\": {", StringComparison.Ordinal));

        Assert.True(Run(deps, Asset("everywhere", "1.0.0", "libeverywhere.so", "linux-x64")));

        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(deps));
        JsonElement entry = json.RootElement.GetProperty("targets").GetProperty(".NETCoreApp,Version=v10.0/linux-x64").GetProperty("everywhere/1.0.0");
        JsonElement native = entry.GetProperty("native").GetProperty("libeverywhere.so");
        Assert.False(native.TryGetProperty("rid", out _));
        Assert.False(entry.TryGetProperty("runtimeTargets", out _));
    }

    /// <summary>
    /// A deps.json that cannot be read (missing, locked, or not JSON) gives ASM0042 at its path,
    /// and the task fails. Never raised by the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    /// <param name="state">"missing", "locked" or "not json".</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("locked")]
    [InlineData("not json")]
    public void It_reports_ASM0042_when_the_deps_file_cannot_be_read(string state)
    {
        string deps = state == "missing" ? _folder.File("App.deps.json") : _folder.Write("App.deps.json", state == "not json" ? "{ not json" : PortableDeps);

        bool result;
        using (state == "locked" ? TestFolder.Lock(deps) : null)
        {
            result = Run(deps, Asset("everywhere", "1.0.0", "libeverywhere.so", "linux-x64"));
        }

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0042", error.Code);
        Assert.Equal(deps, error.File);
    }

    /// <summary>JSON that is not a deps.json the .NET SDK wrote (no runtimeTarget) gives ASM0042 too, and the file stays as it was.</summary>
    [Fact]
    public void It_reports_ASM0042_for_a_file_that_is_not_a_deps_file()
    {
        string deps = _folder.Write("App.deps.json", """{ "something": "else" }""");

        Assert.False(Run(deps, Asset("everywhere", "1.0.0", "libeverywhere.so", "linux-x64")));

        Assert.Equal("ASM0042", Assert.Single(_engine.Errors).Code);
        Assert.Equal("""{ "something": "else" }""", File.ReadAllText(deps));
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();

    /// <summary>A native asset item as the consumer targets hand it over.</summary>
    /// <param name="library">AsmLibraryName.</param>
    /// <param name="version">AsmLibraryVersion.</param>
    /// <param name="relativePath">Its path in the app's output.</param>
    /// <param name="rid">Its RID.</param>
    /// <returns>The item.</returns>
    private static ITaskItem Asset(string library, string version, string relativePath, string rid)
    {
        var item = new TaskItem(relativePath);
        item.SetMetadata("AsmLibraryName", library);
        item.SetMetadata("AsmLibraryVersion", version);
        item.SetMetadata("RelativePath", relativePath);
        item.SetMetadata("RuntimeIdentifier", rid);
        return item;
    }

    /// <summary>Runs the task on a deps.json for the app App.dll.</summary>
    /// <param name="deps">The deps.json file.</param>
    /// <param name="assets">The native assets.</param>
    /// <returns>What Execute returned.</returns>
    private bool Run(string deps, params ITaskItem[] assets) =>
        new AsmAddNativeAssetsToDepsFile { BuildEngine = _engine, DepsFilePath = deps, NativeAssets = assets, MainAssemblyFileName = "App.dll" }.Execute();
}
