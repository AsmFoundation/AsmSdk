using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Xml.Linq;

namespace AsmSdk.Tests.Infrastructure.TestFramework;

/// <summary>
/// Reads what a .NET build or publish left, for tests that check where an asm library went and
/// who can find it: the library's files in an output folder, the <c>deps.json</c> entries the
/// .NET host loads by, the types compiled into an assembly, and the package targets NuGet
/// imported into a project.
/// </summary>
/// <remarks>
/// These are the checks behind "the program runs": a run proves that one machine's build loads,
/// and these prove the other RIDs' builds were delivered too, and by which path (a
/// <c>deps.json</c> entry, the generated loader, or neither). NativeLayoutTests keeps its own
/// private copies of the deps.json and file-list readers, written before this class.
/// </remarks>
public static class BuildOutput
{
    /// <summary>The file name a native library of one stem gets for a RID: <c>add.dll</c>, <c>libadd.so</c> or <c>libadd.dylib</c>.</summary>
    /// <param name="stem">The library's AssemblyName (<c>chainadd</c>).</param>
    /// <param name="rid">A RID (<c>win-x64</c>, <c>linux-musl-arm64</c>, <c>osx-arm64</c>).</param>
    /// <returns>The file name.</returns>
    public static string NativeFileName(string stem, string rid) =>
        rid.StartsWith("win-", StringComparison.Ordinal) ? stem + ".dll"
        : rid.StartsWith("osx-", StringComparison.Ordinal) ? "lib" + stem + ".dylib"
        : "lib" + stem + ".so";

    /// <summary>
    /// Every build of one native library in a folder, at any depth: the files named
    /// <c>&lt;stem&gt;.dll</c>, <c>lib&lt;stem&gt;.so</c> or <c>lib&lt;stem&gt;.dylib</c> (not their
    /// PDBs or import libraries).
    /// </summary>
    /// <param name="folder">An output or publish folder.</param>
    /// <param name="stem">The library's AssemblyName.</param>
    /// <returns>Their paths relative to the folder, with "/", sorted ordinally; empty when the folder does not exist.</returns>
    public static IReadOnlyList<string> NativeFiles(string folder, string stem)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        string[] names = [stem + ".dll", "lib" + stem + ".so", "lib" + stem + ".dylib"];
        return Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Where(file => names.Contains(Path.GetFileName(file), StringComparer.Ordinal))
            .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The native assets a <c>deps.json</c> lists for one library, by kind: each asset under
    /// <c>runtimeTargets</c> (a portable app) or <c>native</c> (an app for one RID), with the
    /// <c>localPath</c> the host loads it from.
    /// </summary>
    /// <param name="depsFile">The deps.json.</param>
    /// <param name="library">The library's key, <c>&lt;id&gt;/&lt;version&gt;</c> (<c>Chain.Asm/1.0.0-t1a2b3c4d</c>).</param>
    /// <returns>"runtimeTargets:&lt;asset&gt;" or "native:&lt;asset&gt;" to the localPath ("" when there is none); empty when the library has no entry.</returns>
    /// <exception cref="FileNotFoundException">The deps.json does not exist.</exception>
    /// <exception cref="JsonException">It is not JSON.</exception>
    /// <exception cref="KeyNotFoundException">It lacks the runtimeTarget or targets sections every deps.json has.</exception>
    public static SortedDictionary<string, string> DepsNativeAssets(string depsFile, string library)
    {
        using JsonDocument deps = JsonDocument.Parse(File.ReadAllText(depsFile));
        string target = deps.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        var assets = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (!deps.RootElement.GetProperty("targets").GetProperty(target).TryGetProperty(library, out JsonElement entry))
        {
            return assets;
        }

        foreach (string kind in new[] { "runtimeTargets", "native" })
        {
            if (entry.TryGetProperty(kind, out JsonElement list))
            {
                foreach (JsonProperty asset in list.EnumerateObject())
                {
                    assets[kind + ":" + asset.Name] = asset.Value.TryGetProperty("localPath", out JsonElement local) ? local.GetString()! : "";
                }
            }
        }

        return assets;
    }

    /// <summary>
    /// The libraries of a <c>deps.json</c> that list a native asset of one stem, for a test that
    /// must know which package delivered the asm library (the asm package itself, or a wrapper
    /// that embeds it).
    /// </summary>
    /// <param name="depsFile">The deps.json.</param>
    /// <param name="stem">The library's AssemblyName.</param>
    /// <returns>The library keys (<c>&lt;id&gt;/&lt;version&gt;</c>), sorted ordinally.</returns>
    /// <exception cref="FileNotFoundException">The deps.json does not exist.</exception>
    /// <exception cref="JsonException">It is not JSON.</exception>
    /// <exception cref="KeyNotFoundException">It lacks the runtimeTarget or targets sections.</exception>
    public static IReadOnlyList<string> DepsLibrariesWithNative(string depsFile, string stem)
    {
        using JsonDocument deps = JsonDocument.Parse(File.ReadAllText(depsFile));
        string target = deps.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        string[] names = [stem + ".dll", "lib" + stem + ".so", "lib" + stem + ".dylib"];
        var libraries = new List<string>();
        foreach (JsonProperty library in deps.RootElement.GetProperty("targets").GetProperty(target).EnumerateObject())
        {
            bool lists = new[] { "runtimeTargets", "native" }.Any(kind =>
                library.Value.TryGetProperty(kind, out JsonElement list)
                && list.EnumerateObject().Any(asset => names.Contains(asset.Name.Split('/')[^1], StringComparer.Ordinal)));
            if (lists)
            {
                libraries.Add(library.Name);
            }
        }

        return libraries.Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The full names of the types an assembly defines (<c>Chainadd.Add</c>), read from its
    /// metadata without loading it, so a test can tell whether a package's C# bindings were
    /// compiled into it.
    /// </summary>
    /// <param name="assembly">A .NET assembly (.dll or .exe).</param>
    /// <returns>Each type definition's namespace and name, nested types as <c>Outer/Inner</c>.</returns>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="BadImageFormatException">It is not a .NET assembly.</exception>
    public static IReadOnlySet<string> TypeNames(string assembly)
    {
        using FileStream stream = File.OpenRead(assembly);
        using var reader = new PEReader(stream);
        if (!reader.HasMetadata)
        {
            throw new BadImageFormatException($"{assembly} has no .NET metadata", assembly);
        }

        MetadataReader metadata = reader.GetMetadataReader();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (TypeDefinitionHandle handle in metadata.TypeDefinitions)
        {
            names.Add(FullName(metadata, metadata.GetTypeDefinition(handle)));
        }

        return names;
    }

    /// <summary>
    /// The package build files NuGet imported into a project for one package: the
    /// <c>build/</c> or <c>buildTransitive/</c> targets and props in its
    /// <c>obj/&lt;project file&gt;.nuget.g.props</c> and <c>.nuget.g.targets</c>.
    /// </summary>
    /// <remarks>
    /// A package's <c>buildTransitive</c> folder is how it reaches projects that only get it as a
    /// dependency of a dependency; this is the evidence that it did, independent of whether the
    /// targets then had anything to do.
    /// </remarks>
    /// <param name="projectFile">The project's file (its obj/ folder is beside it).</param>
    /// <param name="packageId">The package id (any case: NuGet's folders are lower case).</param>
    /// <returns>Each imported file's path inside the package (<c>buildTransitive/netstandard1.0/Chain.Asm.targets</c>), sorted ordinally.</returns>
    /// <exception cref="FileNotFoundException">The project was not restored (no .nuget.g files).</exception>
    public static IReadOnlyList<string> ImportedPackageBuildFiles(string projectFile, string packageId)
    {
        string obj = Path.Combine(Path.GetDirectoryName(projectFile)!, "obj");
        string name = Path.GetFileName(projectFile);
        var imported = new List<string>();
        foreach (string generated in new[] { $"{name}.nuget.g.props", $"{name}.nuget.g.targets" })
        {
            XDocument document = XDocument.Load(Path.Combine(obj, generated));
            foreach (XElement import in document.Descendants().Where(e => e.Name.LocalName == "Import"))
            {
                // "$(NuGetPackageRoot)chain.asm\1.0.0-t...\buildTransitive\netstandard1.0\Chain.Asm.targets":
                // the part after the version folder is the file's path inside the package.
                string project = ((string?)import.Attribute("Project") ?? "").Replace('\\', '/');
                string marker = packageId.ToLowerInvariant() + "/";
                int at = project.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (at < 0)
                {
                    continue;
                }

                string inside = project[(at + marker.Length)..];
                int slash = inside.IndexOf('/');
                imported.Add(slash < 0 ? inside : inside[(slash + 1)..]);
            }
        }

        return imported.Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>A type definition's full name, with its declaring types for a nested one.</summary>
    /// <param name="metadata">The assembly's metadata.</param>
    /// <param name="type">The type.</param>
    /// <returns><c>Namespace.Name</c>, or <c>Namespace.Outer/Inner</c>.</returns>
    private static string FullName(MetadataReader metadata, TypeDefinition type)
    {
        string name = metadata.GetString(type.Name);
        TypeDefinitionHandle declaring = type.GetDeclaringType();
        if (!declaring.IsNil)
        {
            return FullName(metadata, metadata.GetTypeDefinition(declaring)) + "/" + name;
        }

        string space = metadata.GetString(type.Namespace);
        return space.Length == 0 ? name : space + "." + name;
    }
}
