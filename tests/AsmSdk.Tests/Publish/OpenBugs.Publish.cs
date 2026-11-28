using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Publish;

/// <summary>
/// OpenBugs: <c>PublishItemsOutputGroup</c> of an asm project without a RuntimeIdentifier (the RID
/// outer build) is empty, while <c>dotnet publish</c> of the same project publishes every RID into
/// <c>publish/&lt;rid&gt;/</c>. Mirrors dotnet/sdk's PublishItemsOutputGroupTests, which expect the
/// group to name what publish copies.
/// </summary>
/// <remarks>
/// <para>
/// Found: 2026-11-26 (mirrored tests, Publish kind), when <c>PublishItemsOutputGroupTests</c> was
/// written for one RID's build. Pinned as an OpenBugs test on 2026-11-28. Ledger: OB-1 in the
/// catalog plan <c>asmsdk/plans/dotnet-integration.md</c>.
/// </para>
/// <para>
/// Whether this is a bug is the owner's call, which the plan
/// <c>asmsdk/plans/dotnet-integration.md</c> leaves to the OpenBugs review. What reads the group:
/// IDE publish profiles and packaging tools (container and installer builds). A tool that asks a
/// multi-RID asm project for its publish items without a RID gets nothing, and publishes nothing.
/// </para>
/// <para>
/// Reproduction: a library for linux-x64 and win-x64;
/// <c>dotnet msbuild Lib.asmproj -restore -t:PublishItemsOutputGroup -p:Configuration=Release
/// -getTargetResult:PublishItemsOutputGroup</c>.
/// Expected: the files <c>dotnet publish</c> writes, with their paths under the outer publish
/// folder (<c>linux-x64/libadd.so</c>, <c>win-x64/add.dll</c>).
/// Actual (2026-11-28, main a6af505): the target succeeds with no items.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
[OpenBugs]
public sealed class GivenThatWeWantThePublishItemsOfEveryRuntimeIdentifier(SdkUnderTest sdk)
{
    /// <summary>
    /// The RID outer build's group names each RID's library, at the path <c>dotnet publish</c>
    /// gives it under the outer publish folder.
    /// </summary>
    [Fact]
    public void It_lists_every_rids_library_in_the_rid_less_group()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64;win-x64" });

        CommandResult result = sdk.DotnetIn(asset.ProjectFolder,
            ["msbuild", asset.ProjectFile, "-restore", "-t:PublishItemsOutputGroup", "-p:Configuration=Release",
             "-getTargetResult:PublishItemsOutputGroup"]).ShouldPass();

        Assert.Equal(["linux-x64/libadd.so", "win-x64/add.dll"], PublishItemsOutputGroupTests.TargetPaths(result.StdOut, "PublishItemsOutputGroup"));
    }
}
