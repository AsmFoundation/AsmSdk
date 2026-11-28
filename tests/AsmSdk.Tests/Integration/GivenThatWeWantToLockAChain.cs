using System.Text.Json;
using System.Text.Json.Nodes;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// NuGet lock files over a package chain: the app's <c>packages.lock.json</c> names the asm
/// package that arrives two levels down, for the framework and for each RID it restores, and a
/// locked restore stops when the asm package is no longer the one locked. dotnet/sdk has no lock
/// file test to mirror (NuGet.Client owns those); this follows NuGet's documented behavior.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToLockAChain(SdkUnderTest sdk)
{
    /// <summary>
    /// <c>dotnet restore --use-lock-file</c> of an app with two RIDs: the lock file has the
    /// framework's section and one per RID (<c>net10.0/win-x64</c>, <c>net10.0/linux-x64</c>). The
    /// framework's section has the wrapper as Direct and the asm package as Transitive; each RID's
    /// section has the asm package alone, the one package with RID-specific assets
    /// (<c>runtimes/&lt;rid&gt;/native/</c>). Every asm entry is at the chain's version, with its
    /// content hash.
    /// </summary>
    /// <remarks>Measured 2026-11-28 (the first run of this test): NuGet leaves a package with no RID-specific asset, the wrapper, out of the RID sections.</remarks>
    [Fact]
    public void It_locks_the_asm_package_two_levels_down_for_the_framework_and_each_rid()
    {
        ChainAsset chain = LockedChain();
        using JsonDocument lockFile = JsonDocument.Parse(File.ReadAllText(LockFile(chain)));
        JsonElement dependencies = lockFile.RootElement.GetProperty("dependencies");

        string[] sections = [.. dependencies.EnumerateObject().Select(section => section.Name).Order(StringComparer.Ordinal)];
        Assert.Equal(["net10.0", "net10.0/linux-x64", "net10.0/win-x64"], sections);
        Assert.Equal("Direct", dependencies.GetProperty("net10.0").GetProperty(ChainAsset.PackageId("Wrap")).GetProperty("type").GetString());
        foreach (string section in sections)
        {
            JsonElement entries = dependencies.GetProperty(section);
            string[] expected = section.Contains('/') ? [ChainAsset.PackageId("Asm")] : [ChainAsset.PackageId("Asm"), ChainAsset.PackageId("Wrap")];
            Assert.Equal(expected, entries.EnumerateObject().Select(entry => entry.Name).Order(StringComparer.Ordinal));
            JsonElement asm = entries.GetProperty(ChainAsset.PackageId("Asm"));
            Assert.Equal("Transitive", asm.GetProperty("type").GetString());
            Assert.Equal(chain.Version, asm.GetProperty("resolved").GetString());
            Assert.False(string.IsNullOrEmpty(asm.GetProperty("contentHash").GetString()), $"{section}: the asm package has no content hash");
        }
    }

    /// <summary>
    /// A locked restore (<c>--locked-mode</c>) passes as locked, and stops with NU1403 once the asm
    /// package is not the one the lock file names: the test changes the locked content hash,
    /// which is what a repacked package under the same version would look like. The second
    /// restore carries <c>--force</c>, as a build machine's clean restore would.
    /// </summary>
    /// <remarks>
    /// Measured 2026-11-28 (the first run of this test): without <c>--force</c>, restore found the
    /// project "up-to-date" and never read the changed lock file.
    /// </remarks>
    [Fact]
    public void It_stops_a_locked_restore_when_the_asm_package_changed()
    {
        ChainAsset chain = LockedChain();
        sdk.DotnetIn(chain.ProjectFolder("App"), ["restore", chain.ProjectFile("App"), "--locked-mode"]).ShouldPass();

        // Every section's entry for the asm package gets another hash (a valid base64 SHA-512).
        string file = LockFile(chain);
        JsonNode lockFile = JsonNode.Parse(File.ReadAllText(file))!;
        foreach (KeyValuePair<string, JsonNode?> section in lockFile["dependencies"]!.AsObject())
        {
            section.Value![ChainAsset.PackageId("Asm")]!["contentHash"] = Convert.ToBase64String(new byte[64]);
        }

        File.WriteAllText(file, lockFile.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        sdk.DotnetIn(chain.ProjectFolder("App"), ["restore", chain.ProjectFile("App"), "--locked-mode", "--force"])
            .ShouldFail()
            .ShouldHaveStdOutContaining("NU1403")
            .ShouldHaveStdOutContaining(ChainAsset.PackageId("Asm"));
    }

    /// <summary>
    /// The chain both tests start from: the asm package, a C# wrapper package, and an app for two
    /// RIDs (win-x64, linux-x64: a RID-specific restore of each), restored with a lock file.
    /// </summary>
    /// <param name="testMethod">The calling test (filled in by the compiler), which names the copy and its version.</param>
    /// <returns>The chain, packed and the app restored with <c>--use-lock-file</c>.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">A pack or the restore failed.</exception>
    private ChainAsset LockedChain([System.Runtime.CompilerServices.CallerMemberName] string testMethod = "")
    {
        ChainAsset chain = TestAssetsManager.CreateChain(sdk, nameof(GivenThatWeWantToLockAChain), testMethod, null)
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")], configure: app => app.Properties["RuntimeIdentifiers"] = "win-x64;linux-x64");
        chain.PackRequired();
        sdk.DotnetIn(chain.ProjectFolder("App"), ["restore", chain.ProjectFile("App"), "--use-lock-file"]).ShouldPass();
        Assert.True(File.Exists(LockFile(chain)), "restore --use-lock-file wrote no packages.lock.json");
        return chain;
    }

    /// <summary>The app's lock file, beside its project.</summary>
    /// <param name="chain">The chain.</param>
    /// <returns>The path of <c>App/packages.lock.json</c>.</returns>
    private static string LockFile(ChainAsset chain) => Path.Combine(chain.ProjectFolder("App"), "packages.lock.json");
}
