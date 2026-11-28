using System.Text.RegularExpressions;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// The OpenBugs convention, checked over the test sources of all three test projects so that the
/// tag and the files it names can never drift apart. It mirrors NumSharp's OpenBugs category
/// (<c>.claude/rules/tests.md</c> of that repository), adopted by the owner on 2026-11-27.
/// </summary>
/// <remarks>
/// <para>
/// The contract is on <see cref="OpenBugsAttribute"/>: a known-failing reproduction asserts the
/// right behavior, carries the attribute, lives in an <c>OpenBugs.&lt;Area&gt;.cs</c> file, and
/// CI filters its trait out. These checks are what keep the contract cheap to follow:
/// </para>
/// <list type="bullet">
/// <item>A tag outside an OpenBugs file would hide a test from CI without anyone seeing it in
/// the file list.</item>
/// <item>An untagged class in an OpenBugs file would fail CI with a bug everyone already
/// knows.</item>
/// <item>The code registry's exemption (<see cref="IsOpenBugsFile"/>) goes by file name, so the
/// file name must be the truth.</item>
/// </list>
/// <para>Reads sources only, so it runs in milliseconds and needs no build of the other projects.</para>
/// </remarks>
public sealed partial class GivenThatWeHaveOpenBugs
{
    /// <summary>The shared attribute's own source, which names the tag in its documentation and declares it.</summary>
    private const string AttributeSource = "tests/Shared/OpenBugsAttribute.cs";

    /// <summary>
    /// Whether a file is an OpenBugs file: its name is <c>OpenBugs.&lt;Area&gt;.cs</c>, at any
    /// depth of any test project.
    /// </summary>
    /// <param name="path">A file's path, full or relative.</param>
    /// <returns>True for <c>OpenBugs.Publish.cs</c> and its kin; false for any other file.</returns>
    internal static bool IsOpenBugsFile(string path)
    {
        string name = Path.GetFileName(path);
        return name.StartsWith("OpenBugs.", StringComparison.Ordinal) && name.EndsWith(".cs", StringComparison.Ordinal) && name.Length > "OpenBugs..cs".Length;
    }

    /// <summary>
    /// The attribute adds exactly the trait CI filters out (<c>--filter-not-trait
    /// "Category=OpenBugs"</c>): a different name or value would let known bugs fail CI, or
    /// would leave them out of the audit run (<c>--filter-trait</c>).
    /// </summary>
    [Fact]
    public void It_tags_every_test_with_the_category_CI_filters_out()
    {
        Assert.Equal([new KeyValuePair<string, string>("Category", "OpenBugs")], new OpenBugsAttribute().GetTraits());
    }

    /// <summary>
    /// <c>[OpenBugs]</c> appears only in <c>OpenBugs.*.cs</c> files, and in the attribute's own
    /// source. Every known bug is then in a file anyone can list (<c>tests/**/OpenBugs.*.cs</c>).
    /// </summary>
    [Fact]
    public void It_keeps_every_OpenBugs_test_in_an_OpenBugs_file()
    {
        // Code lines only: a comment that names the attribute (as docs here do) uses no tag.
        string[] misplaced = Repository.Files("tests", ".cs")
            .Where(file => !IsOpenBugsFile(file) && Repository.Relative(file) != AttributeSource && Path.GetFileName(file) != $"{nameof(GivenThatWeHaveOpenBugs)}.cs")
            .Where(file => File.ReadLines(file).Any(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && OpenBugsUse().IsMatch(line)))
            .Select(Repository.Relative)
            .ToArray();

        Assert.True(misplaced.Length == 0, "[OpenBugs] outside an OpenBugs.<Area>.cs file: " + string.Join(", ", misplaced));
    }

    /// <summary>
    /// Every class declared in an <c>OpenBugs.*.cs</c> file carries <c>[OpenBugs]</c> on the
    /// class itself. An untagged class there would run in CI and fail it with a known bug.
    /// </summary>
    [Fact]
    public void It_tags_every_class_of_an_OpenBugs_file()
    {
        var untagged = new List<string>();
        foreach (string file in Repository.Files("tests", ".cs").Where(IsOpenBugsFile))
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                Match declaration = ClassDeclaration().Match(lines[i]);
                if (!declaration.Success)
                {
                    continue;
                }

                // The class's own attributes are the lines right above it; doc comments may sit
                // between them, and nothing else does in this repository's style.
                bool tagged = false;
                for (int j = i - 1; j >= 0 && (lines[j].TrimStart().StartsWith('[') || lines[j].TrimStart().StartsWith("///", StringComparison.Ordinal)); j--)
                {
                    tagged |= OpenBugsUse().IsMatch(lines[j]);
                }

                if (!tagged)
                {
                    untagged.Add($"{Repository.Relative(file)}: {declaration.Groups["name"].Value}");
                }
            }
        }

        Assert.True(untagged.Count == 0, "classes in OpenBugs files without [OpenBugs]: " + string.Join(", ", untagged));
    }

    /// <summary>A use of the attribute: <c>[OpenBugs]</c>, or OpenBugs among several attributes in one pair of brackets.</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"\[\s*(?:[\w.]+\s*,\s*)*OpenBugs(?:Attribute)?\s*(?:\]|,|\()")]
    private static partial Regex OpenBugsUse();

    /// <summary>A class declaration at the start of a line (group "name"), with any modifiers.</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"^\s*(?:(?:public|internal|private|protected|sealed|static|abstract|partial|file)\s+)*class\s+(?<name>\w+)")]
    private static partial Regex ClassDeclaration();
}
