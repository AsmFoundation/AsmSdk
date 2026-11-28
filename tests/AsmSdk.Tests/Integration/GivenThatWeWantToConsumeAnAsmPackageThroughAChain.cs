using System.Reflection;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// Three-level chains, the owner's "a second nuget (and a third)": an asm library, a wrapper
/// (level 2), a library over the wrapper (level 3), and an app, each level in C#, F# or Visual
/// Basic, each hop by package or by project, and the wrapper's asm reference a dependency or
/// embedded. Every row builds the app, checks that it carries every RID's library, and runs it.
/// Mirrors dotnet/sdk's GivenThatWeWantToBuildAnAppWithTransitiveProjectRefs and
/// GivenThatWeWantToReferenceAProject (Microsoft.NET.Build.Tests), with native code at the
/// bottom and packages as well as projects in between.
/// </summary>
/// <remarks>
/// <para>
/// The factors give 3 × 3 × 3 × 2 × 2 × 2 × 2 = 432 chains. The rows cover every pair of factor
/// values (pairwise, computed on 2026-11-28 and checked by <see cref="It_keeps_its_rows_pairwise"/>):
/// each two factors meet in every combination at least once, which is where most integration
/// faults sit. 11 rows: the 10 of the first computation, and since OB-3's fix the one that meets
/// the asm hop by package with the embedded shape (an F# wrapper, PrivateAssets="all" on its
/// PackageReference), the only pair the fix made necessary.
/// </para>
/// <para>
/// One combination is a known bug and is left out of the rows (<see cref="IsKnownBug"/>), with
/// its OpenBugs test in <c>OpenBugs.Integration.cs</c>: OB-4, an F# or VB wrapper whose private
/// ProjectReference reaches the app by project at every hop (the files arrive without deps.json
/// entries, and only C# gets the loader). OB-3 (the asm hop by package and embedded: the wrapper's
/// package lost the libraries) was the second until its fix of 2026-11-28.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToConsumeAnAsmPackageThroughAChain(SdkUnderTest sdk)
{
    /// <summary>
    /// One chain: the app builds, its output has every RID's library at NuGet's portable
    /// layout (<c>runtimes/&lt;rid&gt;/native/</c>), and it prints the sum the chain computes.
    /// </summary>
    /// <param name="level2">The wrapper's language.</param>
    /// <param name="level3">The language of the library over the wrapper.</param>
    /// <param name="app">The app's language.</param>
    /// <param name="asmHop">How the wrapper references the asm library.</param>
    /// <param name="shape">Whether the wrapper depends on the asm library or embeds it.</param>
    /// <param name="level2Hop">How level 3 references the wrapper.</param>
    /// <param name="level3Hop">How the app references level 3.</param>
    [Theory]
    [InlineData(DotnetLanguage.CSharp, DotnetLanguage.CSharp, DotnetLanguage.VisualBasic, Hop.Project, Shape.Embedded, Hop.Package, Hop.Project)]
    [InlineData(DotnetLanguage.VisualBasic, DotnetLanguage.CSharp, DotnetLanguage.FSharp, Hop.Package, Shape.Dependency, Hop.Project, Hop.Package)]
    [InlineData(DotnetLanguage.FSharp, DotnetLanguage.FSharp, DotnetLanguage.CSharp, Hop.Project, Shape.Dependency, Hop.Project, Hop.Project)]
    [InlineData(DotnetLanguage.CSharp, DotnetLanguage.VisualBasic, DotnetLanguage.CSharp, Hop.Package, Shape.Dependency, Hop.Package, Hop.Package)]
    [InlineData(DotnetLanguage.FSharp, DotnetLanguage.VisualBasic, DotnetLanguage.FSharp, Hop.Project, Shape.Embedded, Hop.Package, Hop.Package)]
    [InlineData(DotnetLanguage.VisualBasic, DotnetLanguage.VisualBasic, DotnetLanguage.VisualBasic, Hop.Package, Shape.Dependency, Hop.Project, Hop.Project)]
    [InlineData(DotnetLanguage.VisualBasic, DotnetLanguage.FSharp, DotnetLanguage.CSharp, Hop.Project, Shape.Embedded, Hop.Package, Hop.Package)]
    [InlineData(DotnetLanguage.CSharp, DotnetLanguage.FSharp, DotnetLanguage.FSharp, Hop.Package, Shape.Dependency, Hop.Project, Hop.Project)]
    [InlineData(DotnetLanguage.FSharp, DotnetLanguage.FSharp, DotnetLanguage.VisualBasic, Hop.Project, Shape.Embedded, Hop.Project, Hop.Package)]
    [InlineData(DotnetLanguage.FSharp, DotnetLanguage.CSharp, DotnetLanguage.CSharp, Hop.Package, Shape.Dependency, Hop.Package, Hop.Package)]
    [InlineData(DotnetLanguage.FSharp, DotnetLanguage.VisualBasic, DotnetLanguage.CSharp, Hop.Package, Shape.Embedded, Hop.Package, Hop.Project)]
    public void It_runs_an_app_three_levels_above_the_asm_library(DotnetLanguage level2, DotnetLanguage level3, DotnetLanguage app, Hop asmHop, Shape shape, Hop level2Hop, Hop level3Hop)
    {
        // The row's own folder and version: each row is a chain of its own.
        ChainAsset chain = sdk.CreateChain($"{level2}-{level3}-{app}-{asmHop}-{shape}-{level2Hop}-{level3Hop}")
            .AddAsm()
            .AddLibrary("L2", level2, [new("Asm", asmHop, shape)])
            .AddLibrary("L3", level3, [new("L2", level2Hop)])
            .AddApp("App", app, [new("L3", level3Hop)]);
        chain.PackRequired();
        chain.Build("App").ShouldPass();

        Assert.Equal(chain.NativePaths("Asm", "runtimes/{rid}/native"), BuildOutput.NativeFiles(chain.OutputFolder("App"), "chainadd"));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }

    /// <summary>
    /// The rows above meet every pair of factor values that is not a known bug, so an edit that
    /// drops a row, or a factor value, fails here and names the pairs it lost; and no row is a
    /// known bug, which would fail CI with a bug the OpenBugs tests already pin.
    /// </summary>
    [Fact]
    public void It_keeps_its_rows_pairwise()
    {
        object?[][] rows = typeof(GivenThatWeWantToConsumeAnAsmPackageThroughAChain)
            .GetMethod(nameof(It_runs_an_app_three_levels_above_the_asm_library))!
            .GetCustomAttributes<InlineDataAttribute>()
            .Select(attribute => attribute.Data)
            .ToArray();
        Assert.DoesNotContain(rows, row => IsKnownBug(row));

        // Every allowed combination of the seven factors, and the pairs of values it contains.
        object[][] values =
        [
            [.. Enum.GetValues<DotnetLanguage>().Cast<object>()],
            [.. Enum.GetValues<DotnetLanguage>().Cast<object>()],
            [.. Enum.GetValues<DotnetLanguage>().Cast<object>()],
            [.. Enum.GetValues<Hop>().Cast<object>()],
            [.. Enum.GetValues<Shape>().Cast<object>()],
            [.. Enum.GetValues<Hop>().Cast<object>()],
            [.. Enum.GetValues<Hop>().Cast<object>()],
        ];
        IEnumerable<object[]> all = [[]];
        foreach (object[] factor in values)
        {
            all = all.SelectMany(prefix => factor.Select(value => (object[])[.. prefix, value])).ToList();
        }

        HashSet<string> needed = [.. all.Where(row => !IsKnownBug(row)).SelectMany(Pairs)];
        HashSet<string> covered = [.. rows.SelectMany(Pairs)];
        needed.ExceptWith(covered);
        Assert.True(needed.Count == 0, "pairs no row covers: " + string.Join(", ", needed.Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// Whether a combination is one of the known bugs, which the matrix leaves to the OpenBugs
    /// tests: OB-4 (an F# or VB wrapper with a private ProjectReference, and every hop above it by
    /// project). OB-3 (the asm hop by package and embedded) left the list with its fix
    /// (2026-11-28), and its combination is a row now.
    /// </summary>
    /// <param name="row">The row's values, in the theory's parameter order.</param>
    /// <returns>True for a combination with an OpenBugs test.</returns>
    internal static bool IsKnownBug(object?[] row)
    {
        var (level2, asmHop, shape, level2Hop, level3Hop) = ((DotnetLanguage)row[0]!, (Hop)row[3]!, (Shape)row[4]!, (Hop)row[5]!, (Hop)row[6]!);
        return asmHop == Hop.Project && shape == Shape.Embedded && level2Hop == Hop.Project && level3Hop == Hop.Project && level2 != DotnetLanguage.CSharp;
    }

    /// <summary>Every pair of (factor, value) in a row, as text that two rows compare by.</summary>
    /// <param name="row">The row's values.</param>
    /// <returns>"i=value|j=value" for each two factors i &lt; j.</returns>
    private static IEnumerable<string> Pairs(object?[] row)
    {
        for (int i = 0; i < row.Length; i++)
        {
            for (int j = i + 1; j < row.Length; j++)
            {
                yield return $"{i}={row[i]}|{j}={row[j]}";
            }
        }
    }
}
