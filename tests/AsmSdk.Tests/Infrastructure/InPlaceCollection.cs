using Xunit;

namespace AsmSdk.Tests.Infrastructure;

/// <summary>
/// The test classes that build <c>tests/projects</c> and <c>samples</c> in place, which is every
/// class written before the mirrored tests (2026-11-26). xunit runs this collection one test at
/// a time, after the parallel collections have finished.
/// </summary>
/// <remarks>
/// <para>
/// Why serial: these classes build the shared projects where they are (bin/ and obj/ beside
/// the sources), several of them build the same project, and some change its files and restore
/// them (IncrementalBuildTests, WatchTests). Two at once would race.
/// </para>
/// <para>
/// Why after the parallel ones: the mirrored tests (Build/, Clean/, ...) copy their projects
/// from <c>tests/projects</c> (TestFramework/TestAssetsManager). A copy taken while an in-place
/// test had a source changed would copy the change. DisableParallelization makes xunit run
/// this collection only once nothing else runs.
/// </para>
/// <para>
/// A class leaves this collection when it moves to copies of its own, as each kind gets its
/// mirror.
/// </para>
/// </remarks>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class InPlaceCollection
{
    /// <summary>The collection's name, for <c>[Collection(InPlaceCollection.Name)]</c>.</summary>
    public const string Name = "In place: tests/projects and samples";
}
