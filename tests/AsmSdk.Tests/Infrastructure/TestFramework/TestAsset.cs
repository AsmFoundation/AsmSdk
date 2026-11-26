using System.Xml.Linq;

namespace AsmSdk.Tests.Infrastructure.TestFramework;

/// <summary>
/// One test's own copy of a test project, as dotnet/sdk's TestAsset
/// (Microsoft.NET.TestFramework/TestAsset.cs): where it is, its project file, its output
/// folders, and the changes a test makes to it before building.
/// </summary>
/// <remarks>
/// Made by <see cref="TestAssetsManager"/> through <c>SdkUnderTest.CopyTestAsset</c> or
/// <c>SdkUnderTest.CreateTestProject</c>, never by hand: those pick the folder, copy what the
/// project references, and write the root files.
/// </remarks>
public sealed class TestAsset
{
    /// <summary>Creates the description of a copy that already exists on disk.</summary>
    /// <param name="root">The copy's root folder (<c>artifacts/tests/&lt;test&gt;</c>).</param>
    /// <param name="projectFolder">The main project's folder inside it.</param>
    /// <param name="name">The main project's name (its folder's name).</param>
    internal TestAsset(string root, string projectFolder, string name)
    {
        Root = root;
        ProjectFolder = projectFolder;
        Name = name;
    }

    /// <summary>The copy's root folder, <c>artifacts/tests/&lt;test&gt;</c>, with the repository's layout below it.</summary>
    public string Root { get; }

    /// <summary>The main project's folder: <c>&lt;Root&gt;/tests/projects/&lt;Name&gt;</c>.</summary>
    public string ProjectFolder { get; }

    /// <summary>The main project's name, which is also its folder's name.</summary>
    public string Name { get; }

    /// <summary>
    /// The main project file: the folder's only project file (.asmproj, .csproj, .fsproj or
    /// .vbproj), or the one named after the folder when there are several.
    /// </summary>
    /// <exception cref="InvalidOperationException">The folder has no project file, or several and none named after it.</exception>
    public string ProjectFile
    {
        get
        {
            // System.IO.Path spelled out: this class's Path method hides the type's short name.
            string[] projects = Directory.GetFiles(ProjectFolder, "*proj")
                .Where(p => System.IO.Path.GetExtension(p) is ".asmproj" or ".csproj" or ".fsproj" or ".vbproj").ToArray();
            return projects.Length == 1 ? projects[0]
                : projects.FirstOrDefault(p => System.IO.Path.GetFileNameWithoutExtension(p) == Name)
                  ?? throw new InvalidOperationException($"{ProjectFolder} holds {projects.Length} project files and none is named {Name}");
        }
    }

    /// <summary>A path below the main project's folder.</summary>
    /// <param name="parts">The path's parts.</param>
    /// <returns>The full path (it need not exist).</returns>
    public string Path(params string[] parts) => System.IO.Path.Combine([ProjectFolder, .. parts]);

    /// <summary>A folder below the main project's folder, for the folder assertions.</summary>
    /// <param name="parts">The path's parts (none for the project folder itself).</param>
    /// <returns>The folder (it need not exist; the assertions say so when it does not).</returns>
    public DirectoryInfo Folder(params string[] parts) => new(Path(parts));

    /// <summary>
    /// The build output folder of one framework and RID, where the SDK puts an asm project's
    /// binaries: <c>bin/&lt;configuration&gt;/&lt;framework&gt;/&lt;rid&gt;</c>.
    /// </summary>
    /// <param name="configuration">The configuration (Debug, Release).</param>
    /// <param name="targetFramework">freestanding or libc (or a .NET framework for a .csproj).</param>
    /// <param name="rid">The RID, or null for a folder without one (a .NET project's portable build).</param>
    /// <returns>The folder.</returns>
    public DirectoryInfo OutputFolder(string configuration, string targetFramework, string? rid = null) =>
        rid is null ? Folder("bin", configuration, targetFramework) : Folder("bin", configuration, targetFramework, rid);

    /// <summary>Changes the main project file before a build, as dotnet/sdk's WithProjectChanges does.</summary>
    /// <param name="change">What to do to the project's XML.</param>
    /// <returns>This copy, for chaining.</returns>
    /// <exception cref="InvalidOperationException">The main project file cannot be found (see <see cref="ProjectFile"/>).</exception>
    /// <remarks>The file is rewritten by <see cref="XDocument"/>: comments and elements stay, whitespace may change.</remarks>
    public TestAsset WithProjectChanges(Action<XDocument> change) => WithProjectChanges(ProjectFile, change);

    /// <summary>Changes another project file of the copy (a referenced project, a props file).</summary>
    /// <param name="relativePath">The file, relative to the main project's folder (for example "../Everywhere/Everywhere.asmproj").</param>
    /// <param name="change">What to do to its XML.</param>
    /// <returns>This copy, for chaining.</returns>
    /// <exception cref="FileNotFoundException">The file is not in the copy.</exception>
    public TestAsset WithProjectChanges(string relativePath, Action<XDocument> change)
    {
        string file = System.IO.Path.GetFullPath(System.IO.Path.Combine(ProjectFolder, relativePath));
        XDocument project = XDocument.Load(file, LoadOptions.PreserveWhitespace);
        change(project);
        project.Save(file);
        return this;
    }

    /// <summary>Sets a property in the main project file, in a property group of its own at the end.</summary>
    /// <param name="name">The property.</param>
    /// <param name="value">Its value.</param>
    /// <returns>This copy, for chaining.</returns>
    /// <exception cref="InvalidOperationException">The main project file cannot be found.</exception>
    /// <remarks>
    /// At the end, so it wins over the project's own value of the property (MSBuild evaluates
    /// properties in order), as a user's last edit would.
    /// </remarks>
    public TestAsset WithProperty(string name, string value) => WithProjectChanges(project =>
    {
        XNamespace ns = project.Root!.Name.Namespace;
        project.Root.Add(new XElement(ns + "PropertyGroup", new XElement(ns + name, value)));
    });

    /// <summary>Writes a file into the main project's folder (a source, a props file, a launch profile).</summary>
    /// <param name="relativePath">The file, relative to the main project's folder.</param>
    /// <param name="content">Its content.</param>
    /// <returns>This copy, for chaining.</returns>
    public TestAsset WithFile(string relativePath, string content)
    {
        string file = Path(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        return this;
    }
}
