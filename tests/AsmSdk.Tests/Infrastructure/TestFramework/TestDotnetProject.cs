using System.Xml.Linq;

namespace AsmSdk.Tests.Infrastructure.TestFramework;

/// <summary>The three .NET languages a consumer of asm code can be written in.</summary>
public enum DotnetLanguage
{
    /// <summary>C# (<c>.csproj</c>): the only language the package's generated bindings and loader reach today.</summary>
    CSharp,

    /// <summary>F# (<c>.fsproj</c>): compiles its files in the order the project lists them.</summary>
    FSharp,

    /// <summary>Visual Basic (<c>.vbproj</c>): prefixes every namespace with RootNamespace unless that is empty.</summary>
    VisualBasic,
}

/// <summary>
/// A reference of a <see cref="TestDotnetProject"/>: a ProjectReference, a PackageReference, or
/// a central PackageVersion, with any metadata (PrivateAssets, BinariesCopyPath, ...).
/// </summary>
/// <param name="ItemType">The MSBuild item: ProjectReference, PackageReference or PackageVersion.</param>
/// <param name="Include">The project's relative path, or the package id.</param>
/// <param name="Version">The package version, or null (a ProjectReference, or a version managed centrally).</param>
/// <param name="Metadata">More metadata, written as attributes in order; null for none.</param>
public sealed record TestReference(string ItemType, string Include, string? Version = null, IReadOnlyDictionary<string, string>? Metadata = null)
{
    /// <summary>A ProjectReference.</summary>
    /// <param name="relativePath">The referenced project, relative to the referencing project's folder.</param>
    /// <param name="metadata">More metadata, or null.</param>
    /// <returns>The reference.</returns>
    public static TestReference Project(string relativePath, IReadOnlyDictionary<string, string>? metadata = null) =>
        new("ProjectReference", relativePath, null, metadata);

    /// <summary>A PackageReference.</summary>
    /// <param name="id">The package id.</param>
    /// <param name="version">Its version, or null when Directory.Packages.props manages it.</param>
    /// <param name="metadata">More metadata, or null.</param>
    /// <returns>The reference.</returns>
    public static TestReference Package(string id, string? version, IReadOnlyDictionary<string, string>? metadata = null) =>
        new("PackageReference", id, version, metadata);
}

/// <summary>
/// A .NET project (C#, F# or Visual Basic) written by a test into its copy, beside the asm
/// projects (<see cref="TestAsmProject"/>): a library or a program for any target framework,
/// with project, package or central references, any SDK (<c>Microsoft.NET.Sdk</c>,
/// <c>.Web</c>, <c>.Worker</c>), and its sources.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="ConsumerProjects"/> writes one fixed console program per language. This writer
/// is the general form the package chains (<see cref="ChainAsset"/>) are built from: libraries
/// that are packed and referenced again, apps of every kind, and whatever properties a test
/// varies.
/// </para>
/// <para>
/// Footguns the writer handles: F# compiles exactly the files its project lists, in that
/// order, so every source of an F# project becomes a <c>Compile</c> item in the order of
/// <see cref="Sources"/>. Visual Basic prefixes each <c>Namespace</c> with RootNamespace (the
/// project's name by default), so a VB project's RootNamespace is written empty unless the
/// test sets it, and its source's namespaces are the full ones.
/// </para>
/// </remarks>
public sealed class TestDotnetProject
{
    /// <summary>The project's name: its folder's and its file's (<c>&lt;Name&gt;/&lt;Name&gt;.csproj</c>).</summary>
    public required string Name { get; init; }

    /// <summary>The language, which picks the project file's extension and how sources are listed.</summary>
    public DotnetLanguage Language { get; init; } = DotnetLanguage.CSharp;

    /// <summary>The project SDK: <c>Microsoft.NET.Sdk</c>, or <c>.Web</c>, <c>.Worker</c> for those kinds.</summary>
    public string Sdk { get; set; } = "Microsoft.NET.Sdk";

    /// <summary>OutputType (Exe for a program), or null for a library.</summary>
    public string? OutputType { get; set; }

    /// <summary>TargetFramework, or null when <see cref="TargetFrameworks"/> is set.</summary>
    public string? TargetFramework { get; set; } = "net10.0";

    /// <summary>TargetFrameworks ("net8.0;net10.0"), or null for one framework.</summary>
    public string? TargetFrameworks { get; set; }

    /// <summary>More properties, written after the ones above in the order added.</summary>
    public Dictionary<string, string> Properties { get; } = new(StringComparer.Ordinal);

    /// <summary>The project's references, written in order.</summary>
    public List<TestReference> References { get; } = [];

    /// <summary>The sources, by file name relative to the project folder, in compile order (F# lists them in this order).</summary>
    public List<(string Name, string Text)> Sources { get; } = [];

    /// <summary>The project file's extension for <see cref="Language"/>.</summary>
    public string Extension => Language switch
    {
        DotnetLanguage.CSharp => ".csproj",
        DotnetLanguage.FSharp => ".fsproj",
        DotnetLanguage.VisualBasic => ".vbproj",
        _ => throw new InvalidOperationException($"Unknown language {Language}"),
    };

    /// <summary>The project file's name: <c>&lt;Name&gt;&lt;Extension&gt;</c>.</summary>
    public string FileName => Name + Extension;

    /// <summary>The project file's XML.</summary>
    /// <returns>The document's text.</returns>
    public string ToXml()
    {
        var properties = new XElement("PropertyGroup");
        if (OutputType is not null)
        {
            properties.Add(new XElement("OutputType", OutputType));
        }

        if (TargetFrameworks is not null)
        {
            properties.Add(new XElement("TargetFrameworks", TargetFrameworks));
        }
        else if (TargetFramework is not null)
        {
            properties.Add(new XElement("TargetFramework", TargetFramework));
        }

        // VB: an empty RootNamespace, so the namespaces in the sources are the whole names
        // (else "Chain.X" becomes "<ProjectName>.Chain.X").
        if (Language == DotnetLanguage.VisualBasic && !Properties.ContainsKey("RootNamespace"))
        {
            properties.Add(new XElement("RootNamespace", ""));
        }

        foreach ((string name, string value) in Properties)
        {
            properties.Add(new XElement(name, value));
        }

        var project = new XElement("Project", new XAttribute("Sdk", Sdk), properties);
        if (Language == DotnetLanguage.FSharp && Sources.Count > 0)
        {
            project.Add(new XElement("ItemGroup", Sources.Select(source => new XElement("Compile", new XAttribute("Include", source.Name)))));
        }

        if (References.Count > 0)
        {
            project.Add(new XElement("ItemGroup", References.Select(reference =>
            {
                var item = new XElement(reference.ItemType, new XAttribute("Include", reference.Include));
                if (reference.Version is not null)
                {
                    item.Add(new XAttribute("Version", reference.Version));
                }

                foreach ((string name, string value) in reference.Metadata ?? new Dictionary<string, string>())
                {
                    item.Add(new XAttribute(name, value));
                }

                return item;
            })));
        }

        return new XDocument(project).ToString() + Environment.NewLine;
    }

    /// <summary>Writes the project file and its sources into <c>&lt;projectsFolder&gt;/&lt;Name&gt;/</c>.</summary>
    /// <param name="projectsFolder">The copy's projects folder.</param>
    /// <returns>The project file's full path.</returns>
    /// <exception cref="IOException">The files cannot be written.</exception>
    public string WriteTo(string projectsFolder)
    {
        string folder = Path.Combine(projectsFolder, Name);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, FileName);
        File.WriteAllText(file, ToXml());
        foreach ((string name, string text) in Sources)
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        return file;
    }
}
