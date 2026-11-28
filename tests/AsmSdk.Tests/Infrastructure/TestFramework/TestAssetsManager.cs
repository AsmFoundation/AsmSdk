using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace AsmSdk.Tests.Infrastructure.TestFramework;

/// <summary>
/// Copies test projects into a folder that one test owns, as dotnet/sdk's TestAssetsManager
/// does (Microsoft.NET.TestFramework/TestAssetsManager.cs): <c>artifacts/tests/&lt;test&gt;/</c>,
/// laid out like the repository, so a test builds, changes and breaks its copy without touching
/// <c>tests/projects</c>, <c>samples</c> or another test's copy, and the copies can build in
/// parallel.
/// </summary>
/// <remarks>
/// <para>
/// Why a mirror of the repository's layout rather than the asset folder alone: the test projects
/// point into sibling folders 74 times (ProjectReference, Compile, AsmInclude, NativeLibrary,
/// None; counted 2026-11-26), and some point into <c>samples/</c> three levels up. A copy that
/// kept only the asset would break those paths. One that left them pointing at the originals
/// would build shared projects in place, which parallel tests would race on. So every folder a
/// copied project file names is copied too, to the same relative place.
/// </para>
/// <para>
/// The root files of <c>tests/projects</c> and <c>samples</c> (global.json, nuget.config,
/// Directory.Build.props and the like) are copied with their relative paths made absolute,
/// because the copy sits deeper than the originals. They mean what they meant: the local feed
/// is the shared <c>artifacts/packages</c>, which holds the SDK and toolchain packages the
/// fixture packed. A test that packs packages of its own gives them a version or a folder of
/// their own.
/// </para>
/// </remarks>
internal static partial class TestAssetsManager
{
    /// <summary>The folder every copy lives under: <c>artifacts/tests</c>, emptied by the fixture at the start of each run.</summary>
    public static string Root => Path.Combine(Repo.Artifacts, "tests");

    /// <summary>The longest name a copy's folder gets, readable part and hash included.</summary>
    /// <remarks>
    /// The copies' paths must stay under Windows' MAX_PATH (260) for the native tools (NASM,
    /// lld): a checkout folder of about 30 characters, <c>artifacts\tests\</c>, this name,
    /// <c>\tests\projects\&lt;Asset&gt;\obj\Release\freestanding\linux-musl-arm64\</c> and a file
    /// name come to about 210.
    /// </remarks>
    private const int MaxFolderName = 41;

    /// <summary>The project, property and target files whose relative paths decide what else a copy needs.</summary>
    private static readonly string[] ProjectFileExtensions = [".asmproj", ".csproj", ".fsproj", ".vbproj", ".props", ".targets", ".slnx", ".sln"];

    /// <summary>The root files of a folder of projects, which MSBuild, NuGet and the dotnet muxer look for upward.</summary>
    private static readonly string[] RootFiles = ["global.json", "nuget.config", "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"];

    /// <summary>
    /// Copies a test project of <c>tests/projects</c>, and everything its project files point
    /// into, to a fresh folder of the calling test's own.
    /// </summary>
    /// <param name="name">The folder name under <c>tests/projects</c> (also the project's name).</param>
    /// <param name="testClass">The calling test's class, which names the copy's folder.</param>
    /// <param name="testMethod">The calling test's method.</param>
    /// <param name="identifier">What tells this copy from the method's other copies (a theory row's values), or null.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="DirectoryNotFoundException">There is no such test project.</exception>
    /// <exception cref="InvalidOperationException">A project file points outside the repository, where no copy can follow.</exception>
    /// <remarks>
    /// The folder is deleted first if it exists: a test always starts from the sources, never
    /// from what an earlier run of it left.
    /// </remarks>
    public static TestAsset CopyTestAsset(string name, string testClass, string testMethod, string? identifier)
    {
        string source = Path.Combine(Repo.TestProjects, name);
        if (!Directory.Exists(source))
        {
            throw new DirectoryNotFoundException($"No test project tests/projects/{name}");
        }

        string root = PrepareFolder(testClass, testMethod, identifier);
        CopyClosure(Repo.Relative(source), root, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return new TestAsset(root, Path.Combine(root, "tests", "projects", name), name);
    }

    /// <summary>
    /// Writes a project made by a test (and the projects it references) into a fresh folder of
    /// the calling test's own, with the root files of <c>tests/projects</c>.
    /// </summary>
    /// <param name="project">The project to write.</param>
    /// <param name="testClass">The calling test's class, which names the folder.</param>
    /// <param name="testMethod">The calling test's method.</param>
    /// <param name="identifier">What tells this project from the method's others, or null.</param>
    /// <returns>The written project as a test asset.</returns>
    /// <remarks>
    /// The projects go to <c>&lt;folder&gt;/tests/projects/&lt;Name&gt;</c>, where a test project of
    /// the repository would be, so the two kinds of asset behave alike.
    /// </remarks>
    public static TestAsset CreateTestProject(TestAsmProject project, string testClass, string testMethod, string? identifier)
    {
        string root = PrepareFolder(testClass, testMethod, identifier);
        string projects = Path.Combine(root, "tests", "projects");
        WriteRootFiles(Repo.TestProjects, projects);
        project.WriteTo(projects);
        return new TestAsset(root, Path.Combine(projects, project.Name), project.Name);
    }

    /// <summary>
    /// Creates a package chain's folder (<see cref="ChainAsset"/>): the root files of
    /// <c>tests/projects</c>, a package feed of the chain's own wired into the copy's
    /// nuget.config for the <c>Chain.*</c> ids, and a version derived from the test's name.
    /// </summary>
    /// <param name="sdk">The fixture the chain's commands run with.</param>
    /// <param name="testClass">The calling test's class.</param>
    /// <param name="testMethod">The calling test's method.</param>
    /// <param name="identifier">What tells this chain from the method's others, or null.</param>
    /// <returns>The empty chain; its levels are added bottom-up.</returns>
    /// <exception cref="IOException">The folder or its files cannot be written.</exception>
    /// <remarks>
    /// Why a version per test (<c>1.0.0-t&lt;hash&gt;</c>, the same 8 hex digits as the folder's
    /// name): every copy shares the run's NuGet cache, and NuGet serves an id and version it has
    /// cached without looking at the feed again. Two parallel tests that packed Chain.Asm 1.0.0
    /// with different code would get one of the two. With a version of its own, a test only ever
    /// restores its own packages, and the ids stay readable.
    /// </remarks>
    public static ChainAsset CreateChain(SdkUnderTest sdk, string testClass, string testMethod, string? identifier)
    {
        string root = PrepareFolder(testClass, testMethod, identifier);
        string projects = Path.Combine(root, "tests", "projects");
        WriteRootFiles(Repo.TestProjects, projects);
        string feed = Path.Combine(root, "feed");
        Directory.CreateDirectory(feed);
        AddChainFeed(Path.Combine(projects, "nuget.config"), feed);
        return new ChainAsset(sdk, root, projects, feed, "1.0.0-t" + ShortHash(FullName(testClass, testMethod, identifier)));
    }

    /// <summary>
    /// Adds the chain's feed to a copy's nuget.config, mapped to the <see cref="ChainAsset.IdPrefix"/>
    /// ids, beside the shared local feed (the SDK, the toolchain) and nuget.org.
    /// </summary>
    /// <param name="config">The copy's nuget.config.</param>
    /// <param name="feed">The chain's feed folder.</param>
    /// <exception cref="IOException">The file cannot be read or written.</exception>
    /// <exception cref="InvalidOperationException">The file has no packageSources or packageSourceMapping section.</exception>
    /// <remarks>
    /// Package source mapping is on in that config (every id must map to a source), so the feed
    /// needs a pattern of its own. <c>Chain.*</c> is more specific than nuget.org's <c>*</c>, and
    /// NuGet takes the most specific pattern.
    /// </remarks>
    private static void AddChainFeed(string config, string feed)
    {
        XDocument document = XDocument.Load(config);
        XElement configuration = document.Root!;
        XElement sources = configuration.Element("packageSources") ?? throw new InvalidOperationException($"{config} has no packageSources");
        XElement mapping = configuration.Element("packageSourceMapping") ?? throw new InvalidOperationException($"{config} has no packageSourceMapping");
        sources.Add(new XElement("add", new XAttribute("key", "chain"), new XAttribute("value", feed.Replace('\\', '/'))));
        mapping.Add(new XElement("packageSource", new XAttribute("key", "chain"),
            new XElement("package", new XAttribute("pattern", ChainAsset.IdPrefix + "*"))));
        document.Save(config);
    }

    /// <summary>The full name of a test's copy: its class, method and identifier, which the folder's hash is taken of.</summary>
    /// <param name="testClass">The test's class.</param>
    /// <param name="testMethod">The test's method.</param>
    /// <param name="identifier">The copy's identifier within the method, or null.</param>
    /// <returns><c>Class.Method</c> or <c>Class.Method(identifier)</c>.</returns>
    private static string FullName(string testClass, string testMethod, string? identifier) =>
        $"{testClass}.{testMethod}" + (identifier is null ? "" : $"({identifier})");

    /// <summary>The first 8 hex digits (lower case) of the SHA-256 of a copy's full name.</summary>
    /// <param name="fullName">The copy's full name.</param>
    /// <returns>The short hash, unique per test and identifier in practice.</returns>
    private static string ShortHash(string fullName) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fullName)))[..8].ToLowerInvariant();

    /// <summary>Creates the empty folder of one test's copy, with a note naming the test.</summary>
    /// <param name="testClass">The test's class.</param>
    /// <param name="testMethod">The test's method.</param>
    /// <param name="identifier">The copy's identifier within the method, or null.</param>
    /// <returns>The folder's path.</returns>
    private static string PrepareFolder(string testClass, string testMethod, string? identifier)
    {
        string fullName = FullName(testClass, testMethod, identifier);
        string root = Path.Combine(Root, FolderName(testMethod, fullName));
        DeleteFolder(root);

        Directory.CreateDirectory(root);
        // The folder's name is shortened and hashed: this note says which test owns it.
        File.WriteAllText(Path.Combine(root, "test.txt"), fullName + Environment.NewLine);
        return root;
    }

    /// <summary>
    /// Deletes a folder and everything in it, if it exists, waiting up to about ten seconds for
    /// a process that still holds something in it.
    /// </summary>
    /// <remarks>
    /// Why the wait, measured on 2026-11-26: a run started right after another failed in its
    /// fixture's cleanup, every test with it ("The process cannot access the file
    /// '...\artifacts\tests\It_builds_an_app_with_asm_refere-119d6a30\tests\projects\NetConsumer'
    /// because it is being used by another process"). The previous run's last build, under
    /// MSBuild's <c>-mt</c>, had a process still exiting, with its working folder inside the
    /// copy; a few minutes later the folder deleted at once. Windows refuses to delete a folder
    /// that a live process works in or holds a file of; Linux and macOS do not, and never wait
    /// here. Waiting is bounded: a process that holds the folder for good (a compiler server
    /// started there stays up to ten minutes) gets an error that says what to do, not a hang.
    /// </remarks>
    /// <param name="path">The folder.</param>
    /// <exception cref="IOException">The folder is still held after the wait (the message says by what, and what to do); the last attempt's error is the inner exception.</exception>
    /// <exception cref="UnauthorizedAccessException">The same, for a file the system refuses to delete (also retried first).</exception>
    internal static void DeleteFolder(string path)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        int delay = 100;
        while (true)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }

                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && waited.Elapsed < TimeSpan.FromSeconds(10))
            {
                // Held for now: a part of the tree may already be gone, and the next attempt
                // deletes what is left.
                Thread.Sleep(delay);
                delay = Math.Min(delay * 2, 1000);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException(
                    $"Could not delete {path} within {waited.Elapsed.TotalSeconds:0} s: a process still holds something in it, " +
                    "most likely a build of an earlier run that is still exiting, or a compiler server (VBCSCompiler) or MSBuild node " +
                    "whose working folder is inside it. Wait for it to exit (dotnet build-server shutdown stops the servers) and run again.",
                    ex);
            }
        }
    }

    /// <summary>A copy folder's name: the readable start of the method's name and a hash of the whole test name.</summary>
    /// <param name="testMethod">The test's method, the readable part.</param>
    /// <param name="fullName">Class, method and identifier, which the hash makes unique.</param>
    /// <returns>A name of at most <see cref="MaxFolderName"/> characters, safe on every file system.</returns>
    /// <remarks>
    /// The class is in the hash, not the name: mirrored classes all start "GivenThatWeWantTo",
    /// so their names would spend the length budget on a common prefix.
    /// </remarks>
    private static string FolderName(string testMethod, string fullName)
    {
        string readable = UnsafeNameCharacters().Replace(testMethod, "_");
        string hash = ShortHash(fullName);
        int room = MaxFolderName - hash.Length - 1;
        return (readable.Length > room ? readable[..room] : readable) + "-" + hash;
    }

    /// <summary>
    /// Copies a folder of the repository (an asset of <c>tests/projects</c> or a sample) into a
    /// copy, then every folder its project files point into, recursively.
    /// </summary>
    /// <param name="relative">The folder, relative to the repository root, with forward slashes.</param>
    /// <param name="root">The copy's root folder (the repository's layout below it).</param>
    /// <param name="copied">The folders already copied into this copy, so shared references are copied once.</param>
    /// <exception cref="InvalidOperationException">A project file points outside the repository.</exception>
    private static void CopyClosure(string relative, string root, HashSet<string> copied)
    {
        if (!copied.Add(relative))
        {
            return;
        }

        string source = Path.Combine(Repo.Root, relative);
        string target = Path.Combine(root, relative);
        CopyFolder(source, target);

        // The root files of the folder of projects it belongs to (tests/projects, samples): the
        // ones MSBuild, NuGet and the muxer find by searching upward from the copy.
        string parent = Path.GetDirectoryName(source)!;
        string parentTarget = Path.GetDirectoryName(target)!;
        if (copied.Add("root:" + Repo.Relative(parent)))
        {
            WriteRootFiles(parent, parentTarget);
        }

        foreach (string reference in ReferencedFolders(source))
        {
            CopyClosure(reference, root, copied);
        }
    }

    /// <summary>
    /// The folders of the repository that a project folder's files point into: the first two
    /// levels of each relative path that leaves the folder (<c>tests/projects/X</c>,
    /// <c>samples/Y</c>).
    /// </summary>
    /// <param name="folder">The project folder (full path).</param>
    /// <returns>The referenced folders, relative to the repository root, with forward slashes.</returns>
    /// <exception cref="InvalidOperationException">A path leaves the repository, or lands at its top level.</exception>
    /// <remarks>
    /// A path is read up to its first MSBuild expression: <c>../../../samples/Hello.Static/bin/$(Configuration)/...</c>
    /// still names samples/Hello.Static, which is all the copy needs (its build is the test's business).
    /// </remarks>
    private static IEnumerable<string> ReferencedFolders(string folder)
    {
        var found = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        // With the separator: a bare prefix test would take ../EverywhereStatic for a folder of
        // Everywhere, and never copy it.
        string inside = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                     .Where(f => ProjectFileExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase) && !InBuildOutput(folder, f)))
        {
            string text = File.ReadAllText(file);
            foreach (Match match in RelativePath().Matches(text))
            {
                string path = match.Value;
                int expression = path.IndexOf("$(", StringComparison.Ordinal);
                if (expression >= 0)
                {
                    path = path[..expression];
                }

                string full = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, path));
                if (full.StartsWith(inside, StringComparison.OrdinalIgnoreCase) || string.Equals(Path.TrimEndingDirectorySeparator(full), Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string relative = Path.GetRelativePath(Repo.Root, full).Replace('\\', '/');
                string[] parts = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) || parts.Length < 2)
                {
                    throw new InvalidOperationException($"{Repo.Relative(file)} points to {match.Value}, outside the folders a test copy can mirror (tests/projects/<X>, samples/<Y>)");
                }

                // tests/projects/X and samples/Y are each one level deeper than their own root files.
                found.Add(parts[0] == "tests" && parts.Length >= 3 ? $"{parts[0]}/{parts[1]}/{parts[2]}" : $"{parts[0]}/{parts[1]}");
            }
        }

        return found;
    }

    /// <summary>Copies a folder's files and subfolders, without build outputs.</summary>
    /// <param name="source">The folder to copy.</param>
    /// <param name="target">Where the copy goes (created).</param>
    /// <remarks>
    /// bin/ and obj/ are left out at every level: a copy builds from its sources, and the
    /// originals' outputs (from an in-place test, or the developer's IDE) would make its first
    /// build an incremental one.
    /// </remarks>
    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string sub in Directory.EnumerateDirectories(source))
        {
            string name = Path.GetFileName(sub);
            if (!name.Equals("bin", StringComparison.OrdinalIgnoreCase) && !name.Equals("obj", StringComparison.OrdinalIgnoreCase))
            {
                CopyFolder(sub, Path.Combine(target, name));
            }
        }
    }

    /// <summary>Whether a file lies in a bin/ or obj/ folder below a project folder.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="file">A file below it.</param>
    /// <returns>True for a build output, which names nothing a copy needs.</returns>
    private static bool InBuildOutput(string folder, string file) =>
        Path.GetRelativePath(folder, file).Replace('\\', '/').Split('/')
            .Any(part => part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Writes a folder of projects' root files into the copy, each relative path made absolute
    /// from where the original sits.
    /// </summary>
    /// <param name="original">The original folder (tests/projects, samples).</param>
    /// <param name="target">The matching folder of the copy.</param>
    /// <remarks>
    /// Only paths that start with <c>../</c> (optionally after <c>$(MSBuildThisFileDirectory)</c>)
    /// are rewritten: the local feed, the package output folder. Everything else stays as it was,
    /// so the copy's projects see the same SDK version, sources and settings as the originals.
    /// </remarks>
    private static void WriteRootFiles(string original, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string name in RootFiles)
        {
            string file = Path.Combine(original, name);
            if (!File.Exists(file))
            {
                continue;
            }

            string text = RootRelativePath().Replace(File.ReadAllText(file), match =>
            {
                string absolute = Path.GetFullPath(Path.Combine(original, match.Groups["path"].Value));
                // Forward slashes: MSBuild and NuGet take them on every OS, and a trailing slash
                // the original had (a folder property) is kept.
                return absolute.Replace('\\', '/') + (match.Groups["path"].Value.EndsWith('/') && !absolute.EndsWith(Path.DirectorySeparatorChar) ? "/" : "");
            });
            File.WriteAllText(Path.Combine(target, name), text);
        }
    }

    /// <summary>A relative path that climbs out of its folder: one or more <c>../</c> (or <c>..\</c>) and what follows, up to a quote, semicolon or whitespace.</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"(?:\.\.[\\/])+[^""'<>;\s|]*")]
    private static partial Regex RelativePath();

    /// <summary>A relative path in a root file: optionally <c>$(MSBuildThisFileDirectory)</c>, then <c>../</c> steps and the rest (group "path" without the property).</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"(?:\$\(MSBuildThisFileDirectory\))?(?<path>(?:\.\.[\\/])+[^""'<>;\s]*)")]
    private static partial Regex RootRelativePath();

    /// <summary>Characters a folder name should not carry on any OS (theory identifiers bring quotes and commas).</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"[^A-Za-z0-9._-]")]
    private static partial Regex UnsafeNameCharacters();
}
