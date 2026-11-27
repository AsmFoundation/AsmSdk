using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmWriteNativeLibraryLoader, which writes the C# source of the fallback loader that finds an
/// app's asm libraries in their BinariesCopyPath folders (NativeAOT and single-file apps),
/// tested in-process as dotnet/sdk tests its file-writing tasks (GivenAGenerateRuntimeConfigurationFiles,
/// Microsoft.NET.Build.Tasks.Tests): the inputs, the file written, the incremental rewrite, the
/// failure to write.
/// </summary>
public sealed class GivenAnAsmWriteNativeLibraryLoader : IDisposable
{
    /// <summary>The folder the loader is written to.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>A library's layout names it and its folder in the loader, under the class name asked for.</summary>
    [Fact]
    public void It_writes_a_loader_that_names_each_library_and_its_folder()
    {
        AsmWriteNativeLibraryLoader task = Task(_folder.File("obj", "Loader.cs"), Layout("everywhere", "native/linux-x64"));
        task.ClassName = "EverywhereLoader";

        Assert.True(task.Execute());
        Assert.True(task.Written);
        string source = File.ReadAllText(task.OutputPath);
        Assert.Contains("EverywhereLoader", source, StringComparison.Ordinal);
        Assert.Contains("\"everywhere\"", source, StringComparison.Ordinal);
        Assert.Contains("native/linux-x64", source, StringComparison.Ordinal);
    }

    /// <summary>
    /// A program is started, never loaded through [DllImport]: with only programs there is
    /// nothing to load, so no loader is written and Written says so.
    /// </summary>
    [Fact]
    public void It_writes_nothing_for_programs_alone()
    {
        AsmWriteNativeLibraryLoader task = Task(_folder.File("Loader.cs"), Layout("tool", "native/linux-x64", program: true));

        Assert.True(task.Execute());
        Assert.False(task.Written);
        Assert.False(File.Exists(task.OutputPath));
    }

    /// <summary>
    /// The same inputs leave an existing loader as it is (its timestamp included), so an
    /// unchanged build does not recompile the app.
    /// </summary>
    [Fact]
    public void It_leaves_an_unchanged_loader_untouched()
    {
        string output = _folder.File("Loader.cs");
        Assert.True(Task(output, Layout("everywhere", "native")).Execute());
        DateTime first = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(output, first);

        Assert.True(Task(output, Layout("everywhere", "native")).Execute());

        Assert.Equal(first, File.GetLastWriteTimeUtc(output));
    }

    /// <summary>
    /// A loader that cannot be written gives ASM0045 at its path, and the task fails. Never
    /// raised by the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_reports_ASM0045_when_the_loader_cannot_be_written()
    {
        string output = _folder.Write("Loader.cs", "// an older loader");

        bool result;
        using (TestFolder.Lock(output))
        {
            result = Task(output, Layout("everywhere", "native")).Execute();
        }

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0045", error.Code);
        Assert.Equal(output, error.File);
    }

    /// <summary>
    /// A library name no C# string literal can hold (a quote) is refused with ASM0045 too,
    /// rather than written into a loader that would not compile.
    /// </summary>
    [Fact]
    public void It_reports_ASM0045_for_a_name_a_string_literal_cannot_hold()
    {
        AsmWriteNativeLibraryLoader task = Task(_folder.File("Loader.cs"), Layout("bad\"name", "native"));

        Assert.False(task.Execute());
        Assert.Equal("ASM0045", Assert.Single(_engine.Errors).Code);
        Assert.False(File.Exists(task.OutputPath));
    }

    /// <summary>
    /// For .NET Framework (TargetFrameworkIdentifier .NETFramework) the loader loads up front: a
    /// module initializer that calls kernel32's LoadLibraryExW on the fitting build, and the
    /// ModuleInitializerAttribute that .NET Framework lacks; the class names itself (no marker
    /// is left in the source).
    /// </summary>
    [Fact]
    public void It_writes_the_up_front_loader_for_dotnet_framework()
    {
        AsmWriteNativeLibraryLoader task = Task(_folder.File("Loader.cs"), Layout("add", "runtimes/{rid}/native"));
        task.TargetFrameworkIdentifier = ".NETFramework";
        task.ClassName = "FxLoader";

        Assert.True(task.Execute());
        string source = File.ReadAllText(task.OutputPath);
        Assert.Contains("[global::System.Runtime.CompilerServices.ModuleInitializer]", source, StringComparison.Ordinal);
        Assert.Contains("internal static void Load()", source, StringComparison.Ordinal);
        Assert.Contains("LoadLibraryExW", source, StringComparison.Ordinal);
        Assert.Contains("typeof(FxLoader)", source, StringComparison.Ordinal);
        Assert.Contains("namespace System.Runtime.CompilerServices", source, StringComparison.Ordinal);
        Assert.DoesNotContain("@@", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ResolvingUnmanagedDll", source, StringComparison.Ordinal);
    }

    /// <summary>
    /// A project that defines ModuleInitializerAttribute itself (a polyfill package) turns the
    /// SDK's off (AsmGenerateModuleInitializerAttribute=false): the loader is written without it,
    /// so the two never collide (CS0101).
    /// </summary>
    [Fact]
    public void It_leaves_the_attribute_to_a_project_that_defines_it()
    {
        AsmWriteNativeLibraryLoader task = Task(_folder.File("Loader.cs"), Layout("add", "runtimes/{rid}/native"));
        task.TargetFrameworkIdentifier = ".NETFramework";
        task.IncludeModuleInitializerAttribute = false;

        Assert.True(task.Execute());
        string source = File.ReadAllText(task.OutputPath);
        Assert.Contains("[global::System.Runtime.CompilerServices.ModuleInitializer]", source, StringComparison.Ordinal);
        Assert.DoesNotContain("namespace System.Runtime.CompilerServices", source, StringComparison.Ordinal);
    }

    /// <summary>
    /// A library its project marks OptionalOnUnlistedRuntimes (AsmOptional on the layout) is
    /// marked in the loader's table, so the loader never throws its no-fit exception for it;
    /// another library of the same app stays required.
    /// </summary>
    [Fact]
    public void It_marks_an_optional_library_in_the_table()
    {
        AsmWriteNativeLibraryLoader task = Task(_folder.File("Loader.cs"), Layout("extra", "runtimes/{rid}/native", optional: true), Layout("add", "runtimes/{rid}/native"));

        Assert.True(task.Execute());
        string source = File.ReadAllText(task.OutputPath);
        Assert.Contains("new[] { \"extra\", \"runtimes/{rid}/native\", \"true\" }", source, StringComparison.Ordinal);
        Assert.Contains("new[] { \"add\", \"runtimes/{rid}/native\", \"false\" }", source, StringComparison.Ordinal);
        Assert.Contains("has no build that fits this process", source, StringComparison.Ordinal);
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();

    /// <summary>A layout item as AsmResolveNativeLayouts hands it over.</summary>
    /// <param name="importName">AsmImportName, the name [DllImport] uses.</param>
    /// <param name="folder">Folder, where the library is copied.</param>
    /// <param name="program">Whether it is a program (AsmKind=Program).</param>
    /// <param name="optional">Whether its project marks it OptionalOnUnlistedRuntimes (AsmOptional).</param>
    /// <returns>The item.</returns>
    private static ITaskItem Layout(string importName, string folder, bool program = false, bool optional = false)
    {
        var item = new TaskItem(importName);
        item.SetMetadata("AsmImportName", importName);
        item.SetMetadata("Folder", folder);
        item.SetMetadata("AsmKind", program ? "Program" : "Library");
        item.SetMetadata("AsmOptional", optional ? "true" : "false");
        return item;
    }

    /// <summary>The task for an output file and some layouts.</summary>
    /// <param name="output">The loader's path.</param>
    /// <param name="layouts">The layouts.</param>
    /// <returns>The task, ready to execute.</returns>
    private AsmWriteNativeLibraryLoader Task(string output, params ITaskItem[] layouts) =>
        new() { BuildEngine = _engine, OutputPath = output, Layouts = layouts };
}
