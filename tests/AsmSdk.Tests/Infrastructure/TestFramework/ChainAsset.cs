using System.Text;
using System.Xml.Linq;

namespace AsmSdk.Tests.Infrastructure.TestFramework;

/// <summary>How a chain level reaches the level it references.</summary>
public enum Hop
{
    /// <summary>A PackageReference by version: the referenced level is packed into the chain's feed first.</summary>
    Package,

    /// <summary>A ProjectReference: both are built in one go, as in one repository.</summary>
    Project,
}

/// <summary>What the referencing level ships when it is packed itself.</summary>
public enum Shape
{
    /// <summary>A package dependency on the referenced level (NuGet brings it along).</summary>
    Dependency,

    /// <summary><c>PrivateAssets="all"</c>: no dependency; the package carries what it needs itself.</summary>
    Embedded,
}

/// <summary>The forms in which the app at the end of a chain is published and run.</summary>
public enum PublishForm
{
    /// <summary><c>-r &lt;rid&gt;</c>, framework-dependent.</summary>
    Rid,

    /// <summary><c>-r &lt;rid&gt; --self-contained</c>.</summary>
    SelfContained,

    /// <summary><c>-r &lt;rid&gt; --self-contained -p:PublishSingleFile=true</c>.</summary>
    SingleFile,

    /// <summary><c>-r &lt;rid&gt; -p:PublishAot=true</c> (needs the platform linker).</summary>
    NativeAot,

    /// <summary><c>-r &lt;rid&gt; -p:PublishTrimmed=true</c> (self-contained by implication).</summary>
    Trimmed,

    /// <summary><c>-r &lt;rid&gt; -p:PublishReadyToRun=true</c>.</summary>
    ReadyToRun,
}

/// <summary>One reference of a chain level to a lower level.</summary>
/// <param name="Target">The referenced level's name.</param>
/// <param name="Hop">Package (by version) or Project.</param>
/// <param name="Shape">Dependency, or Embedded (<c>PrivateAssets="all"</c>).</param>
/// <param name="BinariesCopyPath">BinariesCopyPath metadata on the reference (a layout preset or folder), or null.</param>
/// <param name="Version">
/// For a package hop, the version the reference asks for, exactly as NuGet reads it (a range
/// <c>[1.0.0-t…, 2.0.0)</c>, a floating <c>1.0.*-*</c>), or null for the chain's own version.
/// Ignored for a project hop.
/// </param>
public readonly record struct ChainReference(string Target, Hop Hop = Hop.Package, Shape Shape = Shape.Dependency, string? BinariesCopyPath = null, string? Version = null);

/// <summary>
/// A package chain in a test's copy, built bottom-up: an asm library at the bottom, .NET
/// libraries (C#, F#, VB) above it that reference the level below by version or by project,
/// and apps at the top. Each level is packed into the chain's own feed, under the chain's own
/// version (<see cref="Version"/>), so parallel tests that pack the same ids never meet in the
/// shared NuGet cache.
/// </summary>
/// <remarks>
/// <para>
/// What every level computes, so a test knows each app's output in advance: the asm library's
/// <c>add_ints(a, b)</c> returns <c>a + b + offset</c>. Each .NET library's
/// <c>Chain.&lt;Name&gt;.Api.Add(a, b)</c> returns the sum of the levels it references. An app
/// prints <c>chain: &lt;sum&gt;</c> for (40, 2), which <see cref="ExpectedLine"/> computes from
/// the graph: 42 per path to an asm library with offset 0.
/// </para>
/// <para>
/// How each language calls an asm level: C# and F# through the bindings the package or project
/// gives them (<c>Chainadd.Add.AddInts</c>; F#'s since the dotnet-integration plan's phase 9) unless
/// told otherwise, VB through a <c>DllImport</c> of its own (no VB bindings). Every level's sources are written
/// in the oldest syntax its language accepts (C# 7.3, block namespaces), so a level for
/// netstandard2.0 or .NET Framework compiles too.
/// </para>
/// <para>
/// Footgun: a level is packed once. Packing it again under the same version would leave the
/// first package in the shared NuGet cache, and the consumers would restore that one. A test
/// that needs another variant builds a second chain (its own identifier, so its own version).
/// </para>
/// </remarks>
public sealed class ChainAsset
{
    /// <summary>The prefix of every chain package id; the chain's nuget.config maps it to the chain's feed.</summary>
    public const string IdPrefix = "Chain.";

    /// <summary>
    /// The asm library's default RIDs: every CI machine's (win-x64, win-arm64, linux-x64,
    /// linux-arm64, osx-arm64) plus osx-x64. A RID list without a CI host's RID fails only on that
    /// host (round 2's lesson, 2026-11-27: win-arm64 was missing from one).
    /// </summary>
    public const string HostRids = "win-x64;win-arm64;linux-x64;linux-arm64;osx-x64;osx-arm64";

    /// <summary>The fixture: every command runs with its environment.</summary>
    private readonly SdkUnderTest _sdk;

    /// <summary>The levels, by name, in the order they were added (bottom-up).</summary>
    private readonly Dictionary<string, Level> _levels = new(StringComparer.Ordinal);

    /// <summary>The copy's central package versions (Directory.Packages.props), by id; used only when <see cref="_central"/>.</summary>
    private readonly SortedDictionary<string, string> _centralVersions = new(StringComparer.Ordinal);

    /// <summary>Whether the copy manages package versions centrally (<see cref="ManageVersionsCentrally"/>).</summary>
    private bool _central;

    /// <summary>Whether central pins also apply to packages that arrive as dependencies (CentralPackageTransitivePinningEnabled).</summary>
    private bool _transitivePinning;

    /// <summary>Creates the chain object over a folder that <see cref="TestAssetsManager.CreateChain"/> prepared.</summary>
    /// <param name="sdk">The fixture.</param>
    /// <param name="root">The test's folder.</param>
    /// <param name="projectsFolder">Where the projects go (<c>&lt;root&gt;/tests/projects</c>, with the root files).</param>
    /// <param name="feed">The chain's own package feed.</param>
    /// <param name="version">The version every level of this chain is packed under.</param>
    internal ChainAsset(SdkUnderTest sdk, string root, string projectsFolder, string feed, string version)
    {
        _sdk = sdk;
        Root = root;
        ProjectsFolder = projectsFolder;
        Feed = feed;
        Version = version;
    }

    /// <summary>The test's folder.</summary>
    public string Root { get; }

    /// <summary>The folder of the chain's projects (one folder per level).</summary>
    public string ProjectsFolder { get; }

    /// <summary>The chain's own package feed, which every pack writes to.</summary>
    public string Feed { get; }

    /// <summary>The version of every package of this chain: <c>1.0.0-t&lt;the test's hash&gt;</c>.</summary>
    public string Version { get; }

    /// <summary>Adds the asm library at the bottom of the chain.</summary>
    /// <param name="name">The level's name: its folder, project and package id (<c>Chain.&lt;Name&gt;</c>).</param>
    /// <param name="offset">What add_ints adds to a + b (0: 42 for (40, 2)), so two chains can tell their asm code apart.</param>
    /// <param name="assemblyName">The library's file name stem (chainadd: chainadd.dll, libchainadd.so) and the bindings' namespace (Chainadd).</param>
    /// <param name="configure">Changes to the project before it is written (RIDs, frameworks, properties), or null.</param>
    /// <returns>This chain.</returns>
    /// <exception cref="ArgumentException">The name is taken.</exception>
    public ChainAsset AddAsm(string name = "Asm", int offset = 0, string assemblyName = "chainadd", Action<TestAsmProject>? configure = null)
    {
        var project = new TestAsmProject { Name = name, AssemblyName = assemblyName, RuntimeIdentifiers = HostRids };
        if (offset != 0)
        {
            // Both syntaxes add the offset, so every RID's build answers alike.
            project.Files["add.asm"] = TestAsmProject.AddIntsNasm.Replace("[ARG1 + ARG2]", $"[ARG1 + ARG2 + {offset}]", StringComparison.Ordinal);
            project.Files["add.s"] = TestAsmProject.AddIntsGnu.Replace("add     w0, w0, w1", $"add     w0, w0, w1\n    add     w0, w0, #{offset}", StringComparison.Ordinal);
        }

        AddPackageProperties(project.Properties, name);
        configure?.Invoke(project);
        project.WriteTo(ProjectsFolder);
        // The RIDs as the project ends up with them: RuntimeIdentifiers is init-only, so a test
        // narrows them through Properties, which the writer puts after it (the later one wins).
        string written = project.Properties.TryGetValue("RuntimeIdentifiers", out string? property) ? property : project.RuntimeIdentifiers ?? "";
        string[] rids = written.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Register(new Level(name, LevelKind.Asm, null, [], Path.Combine(ProjectsFolder, name, name + ".asmproj"), assemblyName, 42 + offset, project.TargetFramework ?? "freestanding", rids));
        return this;
    }

    /// <summary>Adds a .NET library level that references lower levels.</summary>
    /// <param name="name">The level's name: folder, project, assembly, package id (<c>Chain.&lt;Name&gt;</c>) and namespace (<c>Chain.&lt;Name&gt;</c>).</param>
    /// <param name="language">C#, F# or VB.</param>
    /// <param name="references">The lower levels it references, each by package or project.</param>
    /// <param name="useBindings">For C# and F#: call an asm level through its generated bindings (true) or a DllImport of its own (false). Ignored for VB.</param>
    /// <param name="configure">Changes to the project before it is written (frameworks, properties, references), or null.</param>
    /// <returns>This chain.</returns>
    /// <exception cref="ArgumentException">The name is taken, or a reference names a level not added yet.</exception>
    public ChainAsset AddLibrary(string name, DotnetLanguage language, ChainReference[] references, bool useBindings = true, Action<TestDotnetProject>? configure = null) =>
        AddDotnet(name, LevelKind.Library, language, references, useBindings, configure);

    /// <summary>Adds an app at the top: a console program that prints <c>chain: &lt;sum&gt;</c>.</summary>
    /// <param name="name">The app's name.</param>
    /// <param name="language">C#, F# or VB.</param>
    /// <param name="references">The levels it references.</param>
    /// <param name="useBindings">For C# and F#: through the bindings or a DllImport when it references an asm level itself.</param>
    /// <param name="configure">Changes to the project before it is written, or null.</param>
    /// <returns>This chain.</returns>
    /// <exception cref="ArgumentException">The name is taken, or a reference names a level not added yet.</exception>
    public ChainAsset AddApp(string name, DotnetLanguage language, ChainReference[] references, bool useBindings = true, Action<TestDotnetProject>? configure = null) =>
        AddDotnet(name, LevelKind.App, language, references, useBindings, configure);

    /// <summary>The package id of a level: <c>Chain.&lt;Name&gt;</c>.</summary>
    /// <param name="name">The level's name.</param>
    /// <returns>The id.</returns>
    public static string PackageId(string name) => IdPrefix + name;

    /// <summary>A level's project file.</summary>
    /// <param name="name">The level's name.</param>
    /// <returns>The full path.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    public string ProjectFile(string name) => _levels[name].ProjectFile;

    /// <summary>A level's project folder.</summary>
    /// <param name="name">The level's name.</param>
    /// <returns>The full path.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    public string ProjectFolder(string name) => Path.GetDirectoryName(_levels[name].ProjectFile)!;

    /// <summary>Packs one level into the chain's feed (Release, as dotnet pack defaults to).</summary>
    /// <param name="name">The level's name.</param>
    /// <param name="arguments">More dotnet pack arguments.</param>
    /// <returns>The command's result.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    public CommandResult Pack(string name, params string[] arguments) =>
        _sdk.DotnetIn(ProjectFolder(name), ["pack", ProjectFile(name), "-c", "Release", "-o", Feed, .. arguments]);

    /// <summary>Packs every level but the apps, bottom-up, and asserts that each pack passed.</summary>
    /// <returns>This chain.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">A pack failed (its output's tail is the message).</exception>
    public ChainAsset PackAll()
    {
        foreach (Level level in _levels.Values.Where(l => l.Kind != LevelKind.App))
        {
            Pack(level.Name).ShouldPass();
        }

        return this;
    }

    /// <summary>The package a level was packed into.</summary>
    /// <param name="name">The level's name.</param>
    /// <returns>The package, read from the chain's feed.</returns>
    /// <exception cref="FileNotFoundException">The level was not packed.</exception>
    public NuGetPackage Package(string name) => NuGetPackage.Read(Path.Combine(Feed, $"{PackageId(name)}.{Version}.nupkg"));

    /// <summary>Builds one level.</summary>
    /// <param name="name">The level's name.</param>
    /// <param name="arguments">More dotnet build arguments (-c, -r, -p:...).</param>
    /// <returns>The command's result.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    public CommandResult Build(string name, params string[] arguments) =>
        _sdk.DotnetIn(ProjectFolder(name), ["build", ProjectFile(name), .. arguments]);

    /// <summary>Runs a built app's assembly with this machine's dotnet (the portable way).</summary>
    /// <param name="name">The app's name.</param>
    /// <param name="configuration">The configuration it was built in.</param>
    /// <returns>The program's result.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    public CommandResult RunBuilt(string name, string configuration = "Debug")
    {
        Level app = _levels[name];
        string output = Path.Combine(ProjectFolder(name), "bin", configuration, app.TargetFramework);
        return Command.Run("dotnet", [Path.Combine(output, name + ".dll")], output);
    }

    /// <summary>Publishes an app for this machine's RID in one form, into <c>&lt;root&gt;/out-&lt;form&gt;</c>.</summary>
    /// <param name="name">The app's name.</param>
    /// <param name="form">How to publish it.</param>
    /// <param name="arguments">More dotnet publish arguments.</param>
    /// <returns>The command's result.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="form"/> is not one of the defined forms.</exception>
    public CommandResult Publish(string name, PublishForm form, params string[] arguments)
    {
        string rid = Repo.HostRid;
        string[] formArguments = form switch
        {
            PublishForm.Rid => ["-r", rid],
            PublishForm.SelfContained => ["-r", rid, "--self-contained"],
            PublishForm.SingleFile => ["-r", rid, "--self-contained", "-p:PublishSingleFile=true"],
            PublishForm.NativeAot => ["-r", rid, "-p:PublishAot=true"],
            PublishForm.Trimmed => ["-r", rid, "-p:PublishTrimmed=true"],
            PublishForm.ReadyToRun => ["-r", rid, "-p:PublishReadyToRun=true"],
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, "Unknown publish form"),
        };
        return _sdk.DotnetIn(ProjectFolder(name), ["publish", ProjectFile(name), .. formArguments, "-o", PublishFolder(name, form), .. arguments]);
    }

    /// <summary>Where <see cref="Publish"/> puts an app in one form.</summary>
    /// <param name="name">The app's name.</param>
    /// <param name="form">The form.</param>
    /// <returns>The folder's full path.</returns>
    public string PublishFolder(string name, PublishForm form) => Path.Combine(Root, "out", name, form.ToString());

    /// <summary>Runs a published app through its own executable (apphost, single file or native).</summary>
    /// <param name="name">The app's name.</param>
    /// <param name="form">The form it was published in.</param>
    /// <returns>The program's result.</returns>
    public CommandResult RunPublished(string name, PublishForm form)
    {
        string folder = PublishFolder(name, form);
        return Command.Run(Path.Combine(folder, OperatingSystem.IsWindows() ? name + ".exe" : name), [], folder);
    }

    /// <summary>What a level computes for (40, 2): its asm library's answer, or the sum of the levels it references.</summary>
    /// <param name="name">The level's name.</param>
    /// <returns>The value.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    public int ExpectedSum(string name)
    {
        Level level = _levels[name];
        return level.Kind == LevelKind.Asm ? level.AsmValue : level.References.Sum(r => ExpectedSum(r.Target));
    }

    /// <summary>The line an app prints: <c>chain: &lt;sum&gt;</c>.</summary>
    /// <param name="app">The app's name.</param>
    /// <returns>The line.</returns>
    public string ExpectedLine(string app) => $"chain: {ExpectedSum(app)}";

    /// <summary>
    /// Packs only the levels the chain's package hops need, bottom-up, and asserts that each
    /// pack passed: every level some level references by package, and, from each packed level,
    /// what its own pack turns into a package dependency (a <see cref="Hop.Project"/> reference
    /// of <see cref="Shape.Dependency"/>).
    /// </summary>
    /// <remarks>
    /// A chain whose hops are all projects packs nothing, and an asm level embedded by its one
    /// referencing level (<see cref="Shape.Embedded"/>) is not packed on its own, as a user would
    /// not publish it. <see cref="PackAll"/> packs every level regardless.
    /// </remarks>
    /// <returns>This chain.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">A pack failed (its output's tail is the message).</exception>
    public ChainAsset PackRequired()
    {
        var required = new HashSet<string>(
            _levels.Values.SelectMany(level => level.References).Where(r => r.Hop == Hop.Package).Select(r => r.Target),
            StringComparer.Ordinal);

        // A packed level's ProjectReference becomes a dependency of its package (unless private),
        // so that level's package must exist too: follow until nothing new is added.
        bool added = true;
        while (added)
        {
            added = false;
            foreach (Level level in _levels.Values.Where(l => required.Contains(l.Name)).ToList())
            {
                foreach (ChainReference reference in level.References.Where(r => r.Hop == Hop.Project && r.Shape == Shape.Dependency))
                {
                    added |= required.Add(reference.Target);
                }
            }
        }

        foreach (Level level in _levels.Values.Where(l => l.Kind != LevelKind.App && required.Contains(l.Name)))
        {
            Pack(level.Name).ShouldPass();
        }

        return this;
    }

    /// <summary>The RIDs an asm level builds for, as its project lists them.</summary>
    /// <param name="name">The asm level's name.</param>
    /// <returns>The RIDs, in the project's order.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    public IReadOnlyList<string> AsmRids(string name) => _levels[name].Rids;

    /// <summary>A level's build output folder: <c>bin/&lt;configuration&gt;/&lt;framework&gt;</c> beside its project.</summary>
    /// <param name="name">The level's name.</param>
    /// <param name="configuration">The configuration it was built in.</param>
    /// <returns>The folder's full path.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    public string OutputFolder(string name, string configuration = "Debug") =>
        Path.Combine(ProjectFolder(name), "bin", configuration, _levels[name].TargetFramework);

    /// <summary>A .NET level's assembly in its build output (<c>&lt;Name&gt;.dll</c>, for libraries and apps alike).</summary>
    /// <param name="name">The level's name.</param>
    /// <param name="configuration">The configuration it was built in.</param>
    /// <returns>The file's full path.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    public string AssemblyFile(string name, string configuration = "Debug") => Path.Combine(OutputFolder(name, configuration), name + ".dll");

    /// <summary>
    /// Where each RID's build of an asm level lands in an output, under a folder pattern:
    /// <c>runtimes/{rid}/native</c> (NuGet's default for a portable app), <c>native/{rid}</c>,
    /// <c>{rid}</c>, or <c>""</c> (beside the app).
    /// </summary>
    /// <param name="asmName">The asm level's name.</param>
    /// <param name="folder">The pattern; <c>{rid}</c> is replaced by each RID.</param>
    /// <returns>The relative paths with "/", sorted ordinally, one per RID of the level.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    public IReadOnlyList<string> NativePaths(string asmName, string folder)
    {
        Level asm = _levels[asmName];
        return asm.Rids
            .Select(rid => (folder.Length == 0 ? "" : folder.Replace("{rid}", rid, StringComparison.Ordinal) + "/") + BuildOutput.NativeFileName(asm.AssemblyName!, rid))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The type the generated C# bindings of an asm level define: <c>Chainadd.Add</c> (namespace from the library, class from add.asm).</summary>
    /// <param name="asmName">The asm level's name.</param>
    /// <returns>The type's full name, as <see cref="BuildOutput.TypeNames"/> lists it.</returns>
    /// <exception cref="KeyNotFoundException">No such level.</exception>
    public string BindingsType(string asmName) => BindingsNamespace(_levels[asmName]) + ".Add";

    /// <summary>The key a level's package has in a deps.json: <c>Chain.&lt;Name&gt;/&lt;Version&gt;</c>.</summary>
    /// <param name="name">The level's name.</param>
    /// <returns>The key.</returns>
    public string DepsLibrary(string name) => $"{PackageId(name)}/{Version}";

    /// <summary>Writes one .NET level and registers it.</summary>
    /// <param name="name">The level's name.</param>
    /// <param name="kind">Library or App.</param>
    /// <param name="language">Its language.</param>
    /// <param name="references">The lower levels it references.</param>
    /// <param name="useBindings">C#'s way to call an asm level.</param>
    /// <param name="configure">Changes before it is written, or null.</param>
    /// <returns>This chain.</returns>
    /// <exception cref="ArgumentException">The name is taken, or a reference names a level not added yet.</exception>
    private ChainAsset AddDotnet(string name, LevelKind kind, DotnetLanguage language, ChainReference[] references, bool useBindings, Action<TestDotnetProject>? configure)
    {
        foreach (ChainReference reference in references)
        {
            if (!_levels.ContainsKey(reference.Target))
            {
                throw new ArgumentException($"{name} references {reference.Target}, which is not a level of this chain yet: add levels bottom-up", nameof(references));
            }
        }

        var project = new TestDotnetProject { Name = name, Language = language, OutputType = kind == LevelKind.App ? "Exe" : null };
        if (kind == LevelKind.App)
        {
            project.Properties["IsPackable"] = "false";
        }
        else
        {
            AddPackageProperties(project.Properties, name);
        }

        foreach (ChainReference reference in references)
        {
            Level target = _levels[reference.Target];
            var metadata = new Dictionary<string, string>(StringComparer.Ordinal);
            if (reference.Shape == Shape.Embedded)
            {
                metadata["PrivateAssets"] = "all";
            }

            if (reference.BinariesCopyPath is not null)
            {
                metadata["BinariesCopyPath"] = reference.BinariesCopyPath;
            }

            if (reference.Hop == Hop.Project)
            {
                project.References.Add(TestReference.Project($"../{target.Name}/{Path.GetFileName(target.ProjectFile)}", metadata));
            }
            else if (_central)
            {
                // Central package management: no version on the reference (NU1008 otherwise);
                // the first level to name a package pins it at the version it asks for.
                _centralVersions.TryAdd(PackageId(target.Name), reference.Version ?? Version);
                project.References.Add(TestReference.Package(PackageId(target.Name), null, metadata));
            }
            else
            {
                project.References.Add(TestReference.Package(PackageId(target.Name), reference.Version ?? Version, metadata));
            }
        }

        // Under central package management the F# SDK adds no FSharp.Core of its own
        // (DisableImplicitFSharpCoreReference), and an F# app without one fails at run time:
        // name it, as the scenarios' F# projects do (tests/scenarios/Directory.Packages.props).
        if (_central && language == DotnetLanguage.FSharp)
        {
            _centralVersions.TryAdd("FSharp.Core", "10.0.101");
            project.References.Add(TestReference.Package("FSharp.Core", null));
        }

        Level[] targets = references.Select(r => _levels[r.Target]).ToArray();
        bool bindings = language is DotnetLanguage.CSharp or DotnetLanguage.FSharp && useBindings;
        project.Sources.Add(kind == LevelKind.App ? AppSource(language, targets, bindings) : LibrarySource(name, language, targets, bindings));
        configure?.Invoke(project);
        string file = project.WriteTo(ProjectsFolder);
        Register(new Level(name, kind, language, references, file, null, 0, project.TargetFramework ?? project.TargetFrameworks!.Split(';')[0], []));
        if (_central)
        {
            WriteCentralVersions();
        }

        return this;
    }

    /// <summary>
    /// Turns on NuGet's central package management for the whole copy, before any level is
    /// added: a <c>Directory.Packages.props</c> beside the projects pins each package a level
    /// takes by package (at the version that reference asks for), and the references carry no
    /// version of their own, as in a repository that manages versions centrally.
    /// </summary>
    /// <remarks>
    /// F# levels then name FSharp.Core (10.0.101), because the F# SDK adds none under central
    /// management. The asm project needs nothing: its implicit SDK and toolchain references
    /// carry their own versions.
    /// </remarks>
    /// <param name="transitivePinning">
    /// Also <c>CentralPackageTransitivePinningEnabled</c>: a pinned version then applies to a
    /// package that arrives as a dependency of a dependency, which is how an app lifts the asm
    /// package two levels down (<see cref="PinVersion"/>).
    /// </param>
    /// <returns>This chain.</returns>
    /// <exception cref="InvalidOperationException">A level was added already; its project was written with versions.</exception>
    public ChainAsset ManageVersionsCentrally(bool transitivePinning = false)
    {
        if (_levels.Count > 0)
        {
            throw new InvalidOperationException("Turn central package management on before adding levels: the levels written so far carry their versions");
        }

        _central = true;
        _transitivePinning = transitivePinning;
        WriteCentralVersions();
        return this;
    }

    /// <summary>
    /// Pins a package's version in the copy's <c>Directory.Packages.props</c>, replacing any pin
    /// it had: a package no level names (the asm package for an app that gets it through a
    /// wrapper, with transitive pinning), or a new version of one that is named.
    /// </summary>
    /// <remarks>Footgun: a level restored before the pin keeps what it resolved until it restores again.</remarks>
    /// <param name="id">The package id.</param>
    /// <param name="version">The version to pin.</param>
    /// <returns>This chain.</returns>
    /// <exception cref="InvalidOperationException">Central package management is off (<see cref="ManageVersionsCentrally"/>).</exception>
    public ChainAsset PinVersion(string id, string version)
    {
        if (!_central)
        {
            throw new InvalidOperationException("PinVersion needs central package management: call ManageVersionsCentrally first");
        }

        _centralVersions[id] = version;
        WriteCentralVersions();
        return this;
    }

    /// <summary>
    /// A version of the chain's own above <see cref="Version"/> (<c>1.0.1-t&lt;hash&gt;</c> for
    /// <c>1.0.0-t&lt;hash&gt;</c>), for a second package of one id: still this test's alone, so the
    /// shared NuGet cache never serves it to another test.
    /// </summary>
    /// <returns>The version.</returns>
    public string NextVersion() => "1.0.1-" + Version.Split('-', 2)[1];

    /// <summary>Writes the copy's Directory.Packages.props from the pins so far.</summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    private void WriteCentralVersions()
    {
        var properties = new XElement("PropertyGroup", new XElement("ManagePackageVersionsCentrally", "true"));
        if (_transitivePinning)
        {
            properties.Add(new XElement("CentralPackageTransitivePinningEnabled", "true"));
        }

        var document = new XDocument(new XElement("Project",
            new XComment(" Written by a test's package chain (ChainAsset.ManageVersionsCentrally). "),
            properties,
            new XElement("ItemGroup", _centralVersions.Select(pin => new XElement("PackageVersion", new XAttribute("Include", pin.Key), new XAttribute("Version", pin.Value))))));
        File.WriteAllText(Path.Combine(ProjectsFolder, "Directory.Packages.props"), document.ToString() + Environment.NewLine);
    }

    /// <summary>The properties every packed level carries: its id, the chain's version, and NuGet's required metadata.</summary>
    /// <param name="properties">The project's property list.</param>
    /// <param name="name">The level's name.</param>
    private void AddPackageProperties(Dictionary<string, string> properties, string name)
    {
        properties["PackageId"] = PackageId(name);
        properties["Version"] = Version;
        properties["Authors"] = "AsmFoundation tests";
        properties["Description"] = $"Level {name} of a package chain built by AsmSdk's tests.";
    }

    /// <summary>Adds a level, refusing a name already used.</summary>
    /// <param name="level">The level.</param>
    /// <exception cref="ArgumentException">The name is taken.</exception>
    private void Register(Level level)
    {
        if (!_levels.TryAdd(level.Name, level))
        {
            throw new ArgumentException($"The chain already has a level named {level.Name}", nameof(level));
        }
    }

    /// <summary>The expression that calls one referenced level with (a, b) in a language.</summary>
    /// <param name="language">The calling level's language.</param>
    /// <param name="target">The called level.</param>
    /// <param name="bindings">C# and F#: through the generated bindings.</param>
    /// <returns>The expression's text.</returns>
    private static string Call(DotnetLanguage language, Level target, bool bindings)
    {
        if (target.Kind != LevelKind.Asm)
        {
            return language switch
            {
                DotnetLanguage.CSharp => $"global::Chain.{target.Name}.Api.Add(a, b)",
                DotnetLanguage.FSharp => $"Chain.{target.Name}.Api.Add(a, b)",
                _ => $"Global.Chain.{target.Name}.Api.Add(a, b)",
            };
        }

        string native = NativeName(target);
        return language switch
        {
            DotnetLanguage.CSharp when bindings => $"global::{BindingsNamespace(target)}.Add.AddInts(a, b)",
            DotnetLanguage.CSharp => $"{native}(a, b)",
            DotnetLanguage.FSharp when bindings => $"global.{BindingsNamespace(target)}.Add.AddInts(a, b)",
            DotnetLanguage.FSharp => $"Native.{native}(a, b)",
            _ => $"{native}(a, b)",
        };
    }

    /// <summary>The namespace of the bindings an asm library gets: its name with a capital first letter (chainadd: Chainadd).</summary>
    /// <param name="asm">The asm level.</param>
    /// <returns>The namespace.</returns>
    private static string BindingsNamespace(Level asm) => char.ToUpperInvariant(asm.AssemblyName![0]) + asm.AssemblyName[1..];

    /// <summary>The name a DllImport of an asm library's add_ints gets in the calling code.</summary>
    /// <param name="asm">The asm level.</param>
    /// <returns>The name, unique per library.</returns>
    private static string NativeName(Level asm) => BindingsNamespace(asm) + "AddInts";

    /// <summary>The DllImport declarations of the asm levels a level calls without bindings.</summary>
    /// <param name="language">The calling level's language.</param>
    /// <param name="targets">The levels it references.</param>
    /// <param name="bindings">C# and F#: through the bindings (then no declaration is needed).</param>
    /// <param name="indent">The indentation of each declaration line.</param>
    /// <returns>The declarations' text (empty when none is needed).</returns>
    private static string Imports(DotnetLanguage language, Level[] targets, bool bindings, string indent)
    {
        var text = new StringBuilder();
        foreach (Level asm in targets.Where(t => t.Kind == LevelKind.Asm).DistinctBy(t => t.AssemblyName))
        {
            if (language is DotnetLanguage.CSharp or DotnetLanguage.FSharp && bindings)
            {
                continue;
            }

            string native = NativeName(asm);
            text.Append(language switch
            {
                DotnetLanguage.CSharp =>
                    $"{indent}[System.Runtime.InteropServices.DllImport(\"{asm.AssemblyName}\", EntryPoint = \"add_ints\", ExactSpelling = true)]\n" +
                    $"{indent}private static extern int {native}(int a, int b);\n\n",
                DotnetLanguage.FSharp =>
                    $"{indent}[<DllImport(\"{asm.AssemblyName}\", EntryPoint = \"add_ints\", ExactSpelling = true)>]\n" +
                    $"{indent}extern int {native}(int a, int b)\n\n",
                _ =>
                    $"{indent}<DllImport(\"{asm.AssemblyName}\", EntryPoint:=\"add_ints\", ExactSpelling:=True)>\n" +
                    $"{indent}Private Function {native}(a As Integer, b As Integer) As Integer\n" +
                    $"{indent}End Function\n\n",
            });
        }

        return text.ToString();
    }

    /// <summary>A library level's one source: <c>Chain.&lt;Name&gt;.Api.Add(a, b)</c>, the sum of the levels it references.</summary>
    /// <param name="name">The level's name.</param>
    /// <param name="language">Its language.</param>
    /// <param name="targets">The levels it references.</param>
    /// <param name="bindings">C# and F#: through the bindings.</param>
    /// <returns>The source's file name and text.</returns>
    private static (string Name, string Text) LibrarySource(string name, DotnetLanguage language, Level[] targets, bool bindings)
    {
        string sum = targets.Length == 0 ? "0" : string.Join(" + ", targets.Select(t => Call(language, t, bindings)));
        string imports = Imports(language, targets, bindings, language == DotnetLanguage.FSharp ? "    " : "        ");
        return language switch
        {
            DotnetLanguage.CSharp => ("Api.cs", $$"""
                // Written by AsmSdk's chain builder (ChainAsset): level {{name}}, the sum of the levels below it.
                namespace Chain.{{name}}
                {
                    /// <summary>Level {{name}} of the chain.</summary>
                    public static class Api
                    {
                {{imports}}
                        /// <summary>The sum of what the referenced levels compute for (a, b).</summary>
                        /// <param name="a">The first addend.</param>
                        /// <param name="b">The second addend.</param>
                        /// <returns>The sum over every referenced level.</returns>
                        public static int Add(int a, int b)
                        {
                            return {{sum}};
                        }
                    }
                }

                """),
            DotnetLanguage.FSharp => ("Api.fs", $$"""
                // Written by AsmSdk's chain builder (ChainAsset): level {{name}}, the sum of the levels below it.
                namespace Chain.{{name}}

                open System.Runtime.InteropServices

                module internal Native =
                {{(imports.Length == 0 ? "    let unused = 0\n" : imports)}}
                /// Level {{name}} of the chain.
                type Api =
                    /// The sum of what the referenced levels compute for (a, b).
                    static member Add(a: int, b: int) : int = {{sum}}

                """),
            _ => ("Api.vb", $$"""
                ' Written by AsmSdk's chain builder (ChainAsset): level {{name}}, the sum of the levels below it.
                Imports System.Runtime.InteropServices

                Namespace Chain.{{name}}
                    ''' <summary>Level {{name}} of the chain.</summary>
                    Public Module Api
                {{imports}}
                        ''' <summary>The sum of what the referenced levels compute for (a, b).</summary>
                        Public Function Add(a As Integer, b As Integer) As Integer
                            Return {{sum}}
                        End Function
                    End Module
                End Namespace

                """),
        };
    }

    /// <summary>An app's one source: prints <c>chain: &lt;sum&gt;</c> for (40, 2) and exits with 0.</summary>
    /// <param name="language">Its language.</param>
    /// <param name="targets">The levels it references.</param>
    /// <param name="bindings">C# and F#: through the bindings.</param>
    /// <returns>The source's file name and text.</returns>
    private static (string Name, string Text) AppSource(DotnetLanguage language, Level[] targets, bool bindings)
    {
        // The app computes Add(40, 2) of each referenced level; the (a, b) names keep the calls'
        // text the same as in a library.
        string sum = targets.Length == 0 ? "0" : string.Join(" + ", targets.Select(t => Call(language, t, bindings)));
        string imports = Imports(language, targets, bindings, "    ");
        return language switch
        {
            DotnetLanguage.CSharp => ("Program.cs", $$"""
                // Written by AsmSdk's chain builder (ChainAsset): the app at the top of a chain.
                /// <summary>The app at the top of the chain: prints what the chain computes.</summary>
                internal static class Program
                {
                {{imports}}
                    /// <summary>Prints what the chain computes for (40, 2).</summary>
                    /// <returns>0.</returns>
                    private static int Main()
                    {
                        int a = 40;
                        int b = 2;
                        int sum = {{sum}};
                        System.Console.WriteLine("chain: " + sum);
                        return 0;
                    }
                }

                """),
            // Console.WriteLine, not printfn: FSharp.Core's printf is not NativeAOT-safe. Measured
            // 2026-11-28: the publish warns IL2104/IL3053 for FSharp.Core and the program throws
            // NotSupportedException ("...PrintfImpl...CaptureFinal1... is missing native code") at
            // the printfn, after the asm call worked; with Console.WriteLine there is no warning.
            DotnetLanguage.FSharp => ("Program.fs", $$"""
                // Written by AsmSdk's chain builder (ChainAsset): the app at the top of a chain.
                module Program

                open System.Runtime.InteropServices

                module Native =
                {{(imports.Length == 0 ? "    let unused = 0\n" : imports)}}
                [<EntryPoint>]
                let main _ =
                    let a = 40
                    let b = 2
                    let sum = {{sum}}
                    System.Console.WriteLine("chain: " + string sum)
                    0

                """),
            _ => ("Program.vb", $$"""
                ' Written by AsmSdk's chain builder (ChainAsset): the app at the top of a chain.
                Imports System.Runtime.InteropServices

                ''' <summary>The app at the top of the chain: prints what the chain computes.</summary>
                Module Program
                {{imports}}
                    ''' <summary>Prints what the chain computes for (40, 2).</summary>
                    Function Main() As Integer
                        Dim a As Integer = 40
                        Dim b As Integer = 2
                        Dim sum As Integer = {{sum}}
                        System.Console.WriteLine("chain: " & sum)
                        Return 0
                    End Function
                End Module

                """),
        };
    }

    /// <summary>The kinds of chain level.</summary>
    private enum LevelKind
    {
        /// <summary>The asm library at the bottom.</summary>
        Asm,

        /// <summary>A .NET library (packed).</summary>
        Library,

        /// <summary>A program at the top (not packed).</summary>
        App,
    }

    /// <summary>One level as the chain knows it.</summary>
    /// <param name="Name">Its name.</param>
    /// <param name="Kind">Asm, library or app.</param>
    /// <param name="Language">Its .NET language, or null for the asm level.</param>
    /// <param name="References">The lower levels it references.</param>
    /// <param name="ProjectFile">Its project file.</param>
    /// <param name="AssemblyName">The asm library's file stem, or null for .NET levels.</param>
    /// <param name="AsmValue">What the asm library returns for (40, 2); 0 for .NET levels.</param>
    /// <param name="TargetFramework">Its (first) target framework, where its build output goes.</param>
    /// <param name="Rids">The asm library's RuntimeIdentifiers as written; empty for .NET levels.</param>
    private sealed record Level(string Name, LevelKind Kind, DotnetLanguage? Language, ChainReference[] References, string ProjectFile, string? AssemblyName, int AsmValue, string TargetFramework, IReadOnlyList<string> Rids);
}
