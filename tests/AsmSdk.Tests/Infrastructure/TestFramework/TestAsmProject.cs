using System.Security;
using System.Text;

namespace AsmSdk.Tests.Infrastructure.TestFramework;

/// <summary>
/// An .asmproj written by a test, as dotnet/sdk's TestProject
/// (Microsoft.NET.TestFramework/ProjectConstruction/TestProject.cs): its settings, its sources
/// and the projects it references, for the variations that would otherwise each need a folder
/// under <c>tests/projects</c>.
/// </summary>
/// <remarks>
/// Written by <c>SdkUnderTest.CreateTestProject</c> into the calling test's own folder. Without
/// sources of its own it gets the <c>asmlib</c> template's pair, <see cref="AddIntsNasm"/> and
/// <see cref="AddIntsGnu"/>: one exported function that assembles for every RID through the
/// SDK's platform layer (ImplicitUsings, on by default).
/// </remarks>
public sealed class TestAsmProject
{
    /// <summary>
    /// The x64 source of the <c>asmlib</c> template (src/AsmFoundation.Templates/templates/asmlib/add.asm):
    /// <c>add_ints(a, b)</c>, with its PROTO line, for every x64 RID.
    /// </summary>
    public const string AddIntsNasm = """
        ; a + b, wrapping like C#'s unchecked addition.
        PROTO int32_t add_ints(int32_t a, int32_t b)
        FUNCTION add_ints, 2
            lea     eax, [ARG1 + ARG2]
            RETURN
        ENDFUNCTION

        """;

    /// <summary>
    /// The ARM64 source of the <c>asmlib</c> template (add.s): the same function and PROTO line,
    /// in GNU syntax for llvm-mc, for every ARM64 RID.
    /// </summary>
    public const string AddIntsGnu = """
        // a + b, wrapping like C#'s unchecked addition.
        PROTO int32_t add_ints(int32_t a, int32_t b)
        FUNCTION add_ints
            add     w0, w0, w1
            ret
        ENDFUNCTION add_ints

        """;

    /// <summary>The project's name: its folder's and its file's (<c>&lt;Name&gt;/&lt;Name&gt;.asmproj</c>).</summary>
    public required string Name { get; init; }

    /// <summary>TargetFramework (freestanding or libc), or null to leave the SDK's default.</summary>
    public string? TargetFramework { get; init; }

    /// <summary>TargetFrameworks (for example "freestanding;libc"), or null.</summary>
    public string? TargetFrameworks { get; init; }

    /// <summary>OutputType (Library, Exe, ...), or null for the SDK's default (a shared library).</summary>
    public string? OutputType { get; init; }

    /// <summary>RuntimeIdentifiers, or null for the SDK's default (this machine's RID).</summary>
    public string? RuntimeIdentifiers { get; init; }

    /// <summary>AssemblyName, or null for the project's name.</summary>
    public string? AssemblyName { get; init; }

    /// <summary>More properties, written in the order added, after the ones above.</summary>
    public Dictionary<string, string> Properties { get; } = new(StringComparer.Ordinal);

    /// <summary>The project's files by relative path; when empty, the <c>add.asm</c> and <c>add.s</c> of the template.</summary>
    public Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>Projects this one references (written beside it, referenced as <c>../&lt;Name&gt;/&lt;Name&gt;.asmproj</c>).</summary>
    public List<TestAsmProject> ReferencedProjects { get; } = [];

    /// <summary>The project file's XML.</summary>
    /// <returns>The text of <c>&lt;Name&gt;.asmproj</c>.</returns>
    /// <remarks>
    /// The SDK is named without a version: the root global.json written beside the projects pins
    /// the version under test, as tests/projects/global.json does for the repository's own.
    /// </remarks>
    public string ToXml()
    {
        var xml = new StringBuilder();
        xml.AppendLine("<Project Sdk=\"AsmFoundation.Sdk\">");
        xml.AppendLine("  <!-- Written by a test (TestAsmProject). -->");
        var properties = new List<(string Name, string Value)>();
        Add(nameof(TargetFramework), TargetFramework);
        Add(nameof(TargetFrameworks), TargetFrameworks);
        Add(nameof(OutputType), OutputType);
        Add(nameof(RuntimeIdentifiers), RuntimeIdentifiers);
        Add(nameof(AssemblyName), AssemblyName);
        properties.AddRange(Properties.Select(p => (p.Key, p.Value)));
        if (properties.Count > 0)
        {
            xml.AppendLine("  <PropertyGroup>");
            foreach ((string name, string value) in properties)
            {
                xml.AppendLine($"    <{name}>{SecurityElement.Escape(value)}</{name}>");
            }

            xml.AppendLine("  </PropertyGroup>");
        }

        if (ReferencedProjects.Count > 0)
        {
            xml.AppendLine("  <ItemGroup>");
            foreach (TestAsmProject reference in ReferencedProjects)
            {
                xml.AppendLine($"    <ProjectReference Include=\"../{reference.Name}/{reference.Name}.asmproj\" />");
            }

            xml.AppendLine("  </ItemGroup>");
        }

        xml.AppendLine("</Project>");
        return xml.ToString();

        // A property the test set, in this fixed order before the free-form ones.
        void Add(string name, string? value)
        {
            if (value is not null)
            {
                properties.Add((name, value));
            }
        }
    }

    /// <summary>Writes this project and every project it references (each once) into a folder of projects.</summary>
    /// <param name="projectsFolder">The folder that receives <c>&lt;Name&gt;/</c> for each project.</param>
    internal void WriteTo(string projectsFolder) => WriteTo(projectsFolder, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    /// <summary>Writes this project and its references, skipping the ones already written.</summary>
    /// <param name="projectsFolder">The folder of projects.</param>
    /// <param name="written">Names already written: a reference shared by two projects is one project.</param>
    private void WriteTo(string projectsFolder, HashSet<string> written)
    {
        if (!written.Add(Name))
        {
            return;
        }

        string folder = Path.Combine(projectsFolder, Name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, Name + ".asmproj"), ToXml());
        IEnumerable<KeyValuePair<string, string>> files = Files.Count > 0
            ? Files
            : [new("add.asm", AddIntsNasm), new("add.s", AddIntsGnu)];
        foreach ((string relative, string content) in files)
        {
            string file = Path.Combine(folder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }

        foreach (TestAsmProject reference in ReferencedProjects)
        {
            reference.WriteTo(projectsFolder, written);
        }
    }
}
