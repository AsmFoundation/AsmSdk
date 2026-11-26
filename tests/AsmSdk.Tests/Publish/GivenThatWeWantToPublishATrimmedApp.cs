using System.Text.Json;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Publish;

/// <summary>
/// A trimmed .NET app with an asm reference, mirroring dotnet/sdk's trimming tests
/// (GivenThatWeWantToRunILLink, Microsoft.NET.Publish.Tests) and PublishDepsFilePathTests:
/// trimming makes publish write its own deps.json instead of copying the build's, and the SDK
/// must list the asm libraries in that one too.
/// </summary>
/// <remarks>
/// <para>
/// Until this class, the SDK edited the publish folder's deps.json, which the .NET SDK only
/// copies there after the SDK's target ran: a trimmed app's deps.json never listed its asm
/// libraries, and one that kept them in a sub-folder failed with DllNotFoundException when the
/// generated loader was off (CHANGELOG, Fixed). The rows turn that loader off, so the .NET
/// host's own lookup through deps.json is the only way the program can find its library.
/// </para>
/// <para>
/// tests/projects/NetLayout: a C# program that references the eight-RID Everywhere.asmproj
/// with BinariesCopyPath from -p:NetLayoutReference, and prints "&lt;rid&gt; 42 &lt;platform&gt;
/// &lt;os&gt;". It publishes for this machine's RID and runs, so each CI machine proves its own
/// platform. A trimmed publish is self-contained, and downloads the runtime and ILLink packs
/// into the run's fresh NuGet cache the first time.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToPublishATrimmedApp(SdkUnderTest sdk)
{
    /// <summary>
    /// <c>dotnet publish -r &lt;this machine's rid&gt; -p:PublishTrimmed=true</c>: the published
    /// deps.json lists this RID's library as a native asset at the path it was published to
    /// (localPath), and the program loads it from there.
    /// </summary>
    /// <param name="layout">BinariesCopyPath of the reference: "" for the app folder, "native" for a sub-folder.</param>
    [Theory]
    [InlineData("")]
    [InlineData("native")]
    public void It_lists_the_asm_library_in_the_published_deps_file(string layout)
    {
        string rid = CrossPlatformTests.HostBuildRid() ?? throw Skip($"AsmSdk builds no library for this machine ({Repo.HostRid})");
        TestAsset asset = sdk.CopyTestAsset("NetLayout", identifier: layout.Length == 0 ? "app-folder" : layout);

        new PublishCommand(sdk, asset).Execute(
            "-r", rid, "-p:PublishTrimmed=true", $"-p:NetLayoutReference={layout}", "-p:AsmGenerateNativeLibraryLoader=false").ShouldPass();

        string publish = asset.Path("bin", "Release", "net10.0", rid, "publish");
        string library = (layout.Length == 0 ? "" : layout + "/") + CrossPlatformTests.LibraryFile(rid, "everywhere");
        Assert.Equal(
            new SortedDictionary<string, string>(StringComparer.Ordinal) { [library] = library },
            NativeAssets(Path.Combine(publish, "NetLayout.deps.json"), "Test.Everywhere/1.0.0"));
        CommandResult run = Command.Run(Path.Combine(publish, OperatingSystem.IsWindows() ? "NetLayout.exe" : "NetLayout"), [], publish);
        run.ShouldPass().ShouldHaveStdOutContaining($"{rid} 42 {CrossPlatformTests.PlatformCode[rid]} {CrossPlatformTests.OsNameCode[rid]}");
    }

    /// <summary>The "native" assets a deps.json lists for one library of its runtime target.</summary>
    /// <param name="depsFile">The deps.json.</param>
    /// <param name="library">The library key ("Test.Everywhere/1.0.0").</param>
    /// <returns>Each asset's key with its localPath ("" when it has none); empty when the library is not listed.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="JsonException">The file is not JSON.</exception>
    /// <exception cref="KeyNotFoundException">The file has no runtimeTarget or targets: not a deps file.</exception>
    private static SortedDictionary<string, string> NativeAssets(string depsFile, string library)
    {
        using JsonDocument deps = JsonDocument.Parse(File.ReadAllText(depsFile));
        string target = deps.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        var assets = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (deps.RootElement.GetProperty("targets").GetProperty(target).TryGetProperty(library, out JsonElement entry)
            && entry.TryGetProperty("native", out JsonElement native))
        {
            foreach (JsonProperty asset in native.EnumerateObject())
            {
                assets[asset.Name] = asset.Value.TryGetProperty("localPath", out JsonElement local) ? local.GetString()! : "";
            }
        }

        return assets;
    }

    /// <summary>xunit's skip, as an exception to throw where an expression is expected.</summary>
    /// <param name="reason">Why the test cannot run here.</param>
    /// <returns>Never returns: Assert.Skip throws.</returns>
    private static Exception Skip(string reason)
    {
        Assert.Skip(reason);
        return new InvalidOperationException("unreachable: Assert.Skip throws");
    }
}
