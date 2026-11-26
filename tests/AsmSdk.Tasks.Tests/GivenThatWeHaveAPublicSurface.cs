using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// The SDK's public surface as a reviewed baseline, mirroring what dotnet/sdk's Compatibility
/// tests (ApiCompat, package validation) do for assemblies: every name a user's project or a
/// consumer's build can touch is listed in Surface.Shipped.txt, and the test fails when the
/// SDK's files add, rename or remove one until the baseline says so too.
/// </summary>
/// <remarks>
/// <para>
/// The surface of an MSBuild SDK is its names, not its types: the targets a project can hook or
/// call, the properties and item types it reads or sets, its tasks, and its diagnostic codes.
/// Names starting with an underscore are private by MSBuild's convention and stay out.
/// </para>
/// <para>
/// A change to the surface is allowed, the owner's rule being no backward compatibility, but
/// never by accident: <c>ASMSDK_TEST_ACCEPT=1</c> rewrites the baseline, and the diff of
/// Surface.Shipped.txt goes into the commit with the CHANGELOG entry that explains it.
/// </para>
/// </remarks>
public sealed partial class GivenThatWeHaveAPublicSurface
{
    /// <summary>The baseline's first line, which says what the file is.</summary>
    private const string Header = "# AsmFoundation.Sdk's public surface: checked by GivenThatWeHaveAPublicSurface; ASMSDK_TEST_ACCEPT=1 rewrites it.";

    /// <summary>
    /// The surface read from the SDK's files equals the baseline. On a difference, the message
    /// lists what was added and what was removed.
    /// </summary>
    [Fact]
    public void It_matches_the_shipped_baseline()
    {
        string baseline = Repository.Path("tests", "AsmSdk.Tasks.Tests", "Surface.Shipped.txt");
        string[] current = ReadSurface();
        if (Environment.GetEnvironmentVariable("ASMSDK_TEST_ACCEPT") == "1")
        {
            File.WriteAllText(baseline, string.Join("\n", current.Prepend(Header)) + "\n");
            return;
        }

        Assert.True(File.Exists(baseline), "No Surface.Shipped.txt: run with ASMSDK_TEST_ACCEPT=1, then review it before committing");
        string[] shipped = File.ReadAllLines(baseline).Where(line => line.Length > 0 && !line.StartsWith('#')).ToArray();
        string[] added = current.Except(shipped).ToArray();
        string[] removed = shipped.Except(current).ToArray();
        Assert.True(added.Length == 0 && removed.Length == 0,
            $"The SDK's surface changed. Added: {string.Join(", ", added)}. Removed: {string.Join(", ", removed)}. "
            + "If intended, run with ASMSDK_TEST_ACCEPT=1 and commit the baseline with a CHANGELOG entry.");
    }

    /// <summary>The surface is not empty: the reader found the SDK's files (a moved folder would otherwise pass as "no surface").</summary>
    [Fact]
    public void It_reads_the_sdk_files()
    {
        string[] surface = ReadSurface();

        Assert.Contains("target GetAsmConsumerInfo", surface);
        Assert.Contains("property AsmToolchain", surface);
        Assert.Contains("item NativeLibrary", surface);
        Assert.Contains("code ASM0040", surface);
    }

    /// <summary>Reads the surface: public targets, properties, item types, tasks and codes, one "kind name" line each, sorted.</summary>
    /// <returns>The lines.</returns>
    private static string[] ReadSurface()
    {
        var surface = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in SdkFiles())
        {
            XDocument project = XDocument.Load(file);
            foreach (XElement element in project.Descendants())
            {
                string? name = element.Name.LocalName switch
                {
                    "Target" => Line("target", (string?)element.Attribute("Name")),
                    "UsingTask" => Line("task", ((string?)element.Attribute("TaskName"))?.Split('.').Last()),
                    _ when element.Parent?.Name.LocalName == "PropertyGroup" => Line("property", element.Name.LocalName),
                    _ when element.Parent?.Name.LocalName == "ItemGroup" => Line("item", element.Name.LocalName),
                    _ => null,
                };
                if (name is not null)
                {
                    surface.Add(name);
                }
            }

            foreach (Match match in CodeAttribute().Matches(File.ReadAllText(file)))
            {
                surface.Add("code " + match.Groups["code"].Value);
            }
        }

        foreach (string file in Repository.Files("src/AsmFoundation.Sdk.Tasks", ".cs").Concat(Repository.Files("src/AsmFoundation.Sdk.Bindings", ".cs")))
        {
            foreach (Match match in QuotedCode().Matches(File.ReadAllText(file)))
            {
                surface.Add("code " + match.Groups["code"].Value);
            }
        }

        return surface.ToArray();

        // A public name: MSBuild's convention makes a leading underscore private.
        static string? Line(string kind, string? name) =>
            string.IsNullOrEmpty(name) || name.StartsWith('_') ? null : $"{kind} {name}";
    }

    /// <summary>The SDK package's MSBuild files: its Sdk folder, its targets, its consumer targets.</summary>
    /// <returns>The files' full paths.</returns>
    private static IEnumerable<string> SdkFiles() =>
        new[] { "src/AsmFoundation.Sdk/Sdk", "src/AsmFoundation.Sdk/targets", "src/AsmFoundation.Sdk/buildTransitive" }
            .SelectMany(folder => Repository.Files(folder, ".props", ".targets"));

    /// <summary>A code attribute of an MSBuild Error or Warning (group "code").</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"Code=""(?<code>ASM\d{4})""")]
    private static partial Regex CodeAttribute();

    /// <summary>A code in a C# string literal (group "code").</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"""(?<code>ASM\d{4})""")]
    private static partial Regex QuotedCode();
}
