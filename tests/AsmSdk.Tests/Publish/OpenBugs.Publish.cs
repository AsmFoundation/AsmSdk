using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Publish;

/// <summary>
/// Known publish bugs (<see cref="OpenBugsAttribute"/>): each test asserts the behavior AsmSdk
/// should have and fails until the bug is fixed. CI filters them out. The bug ledger of the
/// catalog plan <c>asmsdk/plans/dotnet-integration.md</c> lists each one.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
[OpenBugs]
public sealed class OpenBugsPublish(SdkUnderTest sdk)
{
    /// <summary>
    /// OB-1, PublishItemsOutputGroup of the RID outer build. Found 2026-11-26 (the publish kinds
    /// of the mirrored tests), filed 2026-11-28. <c>dotnet publish</c> of a project with
    /// several RIDs and no <c>-r</c> publishes each RID into its own folder
    /// (<c>publish/&lt;rid&gt;/</c>). But the output group that IDEs, publish profiles and
    /// packaging tools read to learn what a publish copies, asked of the same build, returns no
    /// item, so such a tool publishes nothing.
    /// </summary>
    /// <remarks>
    /// <para>Reproduce: an asm library for linux-x64 and win-x64, then
    /// <c>dotnet msbuild Lib.asmproj -restore -t:PublishItemsOutputGroup -p:Configuration=Release
    /// -getTargetResult:PublishItemsOutputGroup</c>.</para>
    /// <para>Expected: each RID's library with the TargetPath <c>dotnet publish</c> gives it,
    /// <c>linux-x64/libadd.so</c> and <c>win-x64/add.dll</c>. Actual: an empty Items list (the
    /// group runs in the outer build, which has no publish files of its own).</para>
    /// <para>Whether the outer build should answer at all is the owner's call when the ledger is
    /// reviewed. Until then this test holds the answer that matches <c>dotnet publish</c>.</para>
    /// </remarks>
    [Fact]
    public void It_lists_every_runtime_identifiers_files_in_the_outer_builds_output_group()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64;win-x64" });

        CommandResult result = sdk.DotnetIn(asset.ProjectFolder,
            ["msbuild", asset.ProjectFile, "-restore", "-t:PublishItemsOutputGroup", "-p:Configuration=Release",
             "-getTargetResult:PublishItemsOutputGroup"]).ShouldPass();

        Assert.Equal(["linux-x64/libadd.so", "win-x64/add.dll"], PublishItemsOutputGroupTests.TargetPaths(result.StdOut, "PublishItemsOutputGroup"));
    }
}
