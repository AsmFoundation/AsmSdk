using System.IO.Compression;
using System.Xml.Linq;

namespace AsmSdk.Tests.Infrastructure.TestFramework;

/// <summary>One dependency of a package's nuspec, as NuGet wrote it.</summary>
/// <param name="TargetFramework">The dependency group's targetFramework, or null for a group without one.</param>
/// <param name="Id">The dependency's package id.</param>
/// <param name="Version">Its version (range) as written.</param>
/// <param name="Exclude">The exclude attribute ("Build,Analyzers" by NuGet's default), or null.</param>
public sealed record NuGetDependency(string? TargetFramework, string Id, string Version, string? Exclude);

/// <summary>
/// A packed .nupkg read as the zip it is: its entries and its nuspec (id, version,
/// dependencies), so a test pins what each level of a chain ships without restoring it.
/// </summary>
/// <remarks>
/// Read once, into memory, and the file is closed: a test may pack again or delete the copy
/// afterwards. The nuspec's namespace differs by schema version, so elements are found by
/// local name.
/// </remarks>
public sealed class NuGetPackage
{
    /// <summary>Reads a package.</summary>
    /// <param name="path">The .nupkg file.</param>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The file is not a zip archive.</exception>
    /// <exception cref="InvalidOperationException">The package has no .nuspec at its root, or more than one.</exception>
    private NuGetPackage(string path)
    {
        Path = path;
        using ZipArchive zip = ZipFile.OpenRead(path);
        Entries = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        ZipArchiveEntry nuspec = zip.Entries.Single(e => !e.FullName.Contains('/') && e.FullName.EndsWith(".nuspec", StringComparison.Ordinal));
        using Stream stream = nuspec.Open();
        Nuspec = XDocument.Load(stream).Root!;
    }

    /// <summary>The package file.</summary>
    public string Path { get; }

    /// <summary>Every entry, with "/" separators, in ordinal order.</summary>
    public IReadOnlyList<string> Entries { get; }

    /// <summary>The nuspec's root element (&lt;package&gt;).</summary>
    public XElement Nuspec { get; }

    /// <summary>The nuspec's &lt;metadata&gt;.</summary>
    public XElement Metadata => Nuspec.Elements().Single(e => e.Name.LocalName == "metadata");

    /// <summary>The package id the nuspec declares.</summary>
    public string Id => MetadataValue("id");

    /// <summary>The version the nuspec declares.</summary>
    public string Version => MetadataValue("version");

    /// <summary>Every dependency of every group, in nuspec order.</summary>
    public IReadOnlyList<NuGetDependency> Dependencies
    {
        get
        {
            XElement? dependencies = Metadata.Elements().SingleOrDefault(e => e.Name.LocalName == "dependencies");
            if (dependencies is null)
            {
                return [];
            }

            var list = new List<NuGetDependency>();
            foreach (XElement node in dependencies.Elements())
            {
                // Either <group targetFramework="..."> with <dependency>s, or <dependency>s directly (no groups).
                IEnumerable<XElement> items = node.Name.LocalName == "group" ? node.Elements() : [node];
                string? framework = node.Name.LocalName == "group" ? node.Attribute("targetFramework")?.Value : null;
                list.AddRange(items.Where(e => e.Name.LocalName == "dependency").Select(e =>
                    new NuGetDependency(framework, e.Attribute("id")!.Value, e.Attribute("version")?.Value ?? "", e.Attribute("exclude")?.Value)));
            }

            return list;
        }
    }

    /// <summary>Reads a package.</summary>
    /// <param name="path">The .nupkg file.</param>
    /// <returns>The package.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The file is not a zip archive.</exception>
    /// <exception cref="InvalidOperationException">The package has no .nuspec at its root, or more than one.</exception>
    public static NuGetPackage Read(string path) => new(path);

    /// <summary>The entries under a folder of the package ("runtimes/", "contentFiles/").</summary>
    /// <param name="prefix">The folder, with its trailing "/".</param>
    /// <returns>The matching entries, in ordinal order.</returns>
    public IReadOnlyList<string> EntriesUnder(string prefix) => Entries.Where(e => e.StartsWith(prefix, StringComparison.Ordinal)).ToList();

    /// <summary>The text of one element of the nuspec's metadata.</summary>
    /// <param name="name">The element's local name.</param>
    /// <returns>Its value.</returns>
    /// <exception cref="InvalidOperationException">No such element, or more than one.</exception>
    private string MetadataValue(string name) => Metadata.Elements().Single(e => e.Name.LocalName == name).Value;
}
