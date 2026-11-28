using Xunit.v3;

namespace AsmSdk.Testing;

/// <summary>
/// Marks a known-failing reproduction of a bug that was found and is not fixed yet: the test
/// asserts the RIGHT behavior, so it fails until the bug is fixed. CI leaves the category out;
/// a local run includes it. Mirrors NumSharp's <c>[OpenBugs]</c> (its <c>.claude/rules/tests.md</c>),
/// the owner's rule of 2026-11-27: "we have detected a bug and we are not fixing it now but rather
/// continuing to add coverage".
/// </summary>
/// <remarks>
/// <para>
/// The attribute adds the xunit v3 trait <c>Category=OpenBugs</c>, which Microsoft.Testing.Platform
/// filters by:
/// </para>
/// <list type="bullet">
/// <item>CI: <c>--filter-not-trait "Category=OpenBugs"</c> on every <c>dotnet test</c> step, so
/// a known bug never fails a build while coverage keeps growing;</item>
/// <item>only the known bugs, to see whether one is fixed:
/// <c>--filter-trait "Category=OpenBugs"</c>;</item>
/// <item>everything, known bugs included: no filter (the local default, as in NumSharp).</item>
/// </list>
/// <para>
/// Rules (checked by <c>GivenThatWeHaveOpenBugs</c> in AsmSdk.Tasks.Tests): an OpenBugs test lives
/// in a file named <c>OpenBugs.&lt;Area&gt;.cs</c> in its kind folder (a bug of no single area:
/// <c>OpenBugs.cs</c> at the project's root), its class is named like any other test of the suite
/// (<c>GivenThatWeWant…</c>, dotnet/sdk's style), every class in such a file carries this
/// attribute, and no other file uses it. Its summary says what is wrong; its remarks say when the
/// bug was found, how to reproduce it, and expected against actual. A row in the bug ledger of
/// the catalog plan (<c>asmsdk/plans/dotnet-integration.md</c>) points at it. When the bug is
/// fixed and the test passes on every machine, remove the attribute, move the test to an ordinary
/// file of its folder, and rewrite its summary as the regression pin it has become. The ASM code
/// registry does not count an OpenBugs test as asserting a code: the code is not proven until the
/// test passes.
/// </para>
/// <para>
/// Footgun: the attribute is not a skip. The test still runs whenever no filter excludes the
/// category, and it must fail for the documented reason. A test that fails for another reason
/// hides a second bug, and one that passes means the bug is fixed and the tag must come off.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class OpenBugsAttribute : Attribute, ITraitAttribute
{
    /// <summary>The trait's name, as the filters spell it.</summary>
    public const string TraitName = "Category";

    /// <summary>The trait's value, as the filters spell it.</summary>
    public const string TraitValue = "OpenBugs";

    /// <summary>The trait this attribute adds to every test it covers.</summary>
    /// <returns><c>Category=OpenBugs</c>, the one trait CI filters out.</returns>
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new(TraitName, TraitValue)];
}
