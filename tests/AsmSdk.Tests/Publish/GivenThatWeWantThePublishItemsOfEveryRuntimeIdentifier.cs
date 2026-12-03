using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Publish;

/// <summary>
/// <c>PublishItemsOutputGroup</c> of an asm project without a RuntimeIdentifier (the RID outer
/// build) names every RID's library, at the path <c>dotnet publish</c> of the same project gives it
/// (<c>&lt;rid&gt;/</c> under the publish folder). It guards what IDE publish profiles and packaging
/// tools (container and installer builds) read to learn what a publish copies, without
/// publishing: with an empty group, such a tool publishes nothing of a multi-RID asm project.
/// Mirrors dotnet/sdk's PublishItemsOutputGroupTests, which expect the group to name what publish
/// copies.
/// </summary>
/// <remarks>
/// <para>
/// A regression test since 2026-11-28. Before, it was OpenBugs OB-1 of the catalog plan
/// <c>asmsdk/plans/dotnet-integration.md</c>: found 2026-11-26 (mirrored tests, Publish kind) and
/// filed 2026-11-28, when the target succeeded with no items (main a73f00b). The fix, 3dc9096, asks
/// every inner build for its own group and lists each item under its RID's folder.
/// </para>
/// <para>
/// This case is the library alone and checks the names. The fix's own test,
/// <see cref="PublishItemsOutputGroupTests.It_lists_every_runtime_identifiers_files_under_its_folder_in_the_outer_build"/>,
/// adds a project file marked for publish and compares every item with what the publish writes,
/// path by path.
/// </para>
/// <para>
/// The query: <c>dotnet msbuild Lib.asmproj -restore -t:PublishItemsOutputGroup
/// -p:Configuration=Release -getTargetResult:PublishItemsOutputGroup</c>, for a library of
/// linux-x64 and win-x64.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantThePublishItemsOfEveryRuntimeIdentifier(SdkUnderTest sdk)
{
    /// <summary>
    /// The RID outer build's group names each RID's library, at the path <c>dotnet publish</c>
    /// gives it under the outer publish folder (<c>linux-x64/libadd.so</c>, <c>win-x64/add.dll</c>),
    /// and nothing else: the C header and the API file are not published.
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
