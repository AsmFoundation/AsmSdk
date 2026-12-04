using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmWritePackageConsumerTargets, which writes the targets file an asm package carries for the
/// projects that consume it (PackageTests and NativeLayoutTests consume such packages end to
/// end), tested here on the file it writes and on the failure to write it (ASM0061).
/// </summary>
public sealed class GivenAnAsmWritePackageConsumerTargets : IDisposable
{
    /// <summary>The folder of the targets file.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>The package's targets file is an MSBuild project, written where asked.</summary>
    [Fact]
    public void It_writes_an_msbuild_targets_file()
    {
        var task = new AsmWritePackageConsumerTargets { BuildEngine = _engine, PackageId = "Test.Lib", PackageVersion = "1.0.0", OutputPath = _folder.File("build", "Test.Lib.targets") };

        Assert.True(task.Execute());
        Assert.Empty(_engine.Errors);
        Assert.StartsWith("<Project", File.ReadAllText(task.OutputPath).TrimStart(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The deps.json localPath the .NET 10 SDKs leave out (CI run 46701351085, the owner's "Fix it
    /// in 0.5.0" of 2026-12-04): the package's targets declare their own inline task
    /// (RoslynCodeTaskFactory, named for the package) and run it after the build's and the
    /// publish's deps.json are written, only on a .NET SDK below 11 and only for the files the
    /// package moved. The file stays a well-formed MSBuild project, and the task's C# holds no
    /// $( @( or %( sequence (MSBuild hands the Task body to the factory as written; the rule
    /// keeps a later edit from depending on that).
    /// </summary>
    /// <remarks>
    /// The edit itself is proven end to end: GivenThatWeWantToMoveBinariesThroughAChain asserts
    /// each moved file's localPath, which CI's x64 machines check with SDK 10.0.404.
    /// </remarks>
    [Fact]
    public void It_writes_the_deps_localPath_task_for_the_dotnet_10_SDKs()
    {
        var task = new AsmWritePackageConsumerTargets
        {
            BuildEngine = _engine,
            PackageId = "Test.Lib",
            PackageVersion = "1.0.0",
            LibraryNames = [new Microsoft.Build.Utilities.TaskItem("lib")],
            OutputPath = _folder.File("build", "Test.Lib.targets"),
        };

        Assert.True(task.Execute());
        var project = System.Xml.Linq.XDocument.Load(task.OutputPath).Root!;
        System.Xml.Linq.XElement usingTask = Assert.Single(project.Elements("UsingTask"), e => (string?)e.Attribute("TaskName") == "_AsmPackageDepsLocalPaths_Test_Lib");
        Assert.Equal("RoslynCodeTaskFactory", (string?)usingTask.Attribute("TaskFactory"));
        string code = usingTask.Element("Task")!.Element("Code")!.Value;
        Assert.Contains("\"localPath\"", code, StringComparison.Ordinal);
        Assert.DoesNotContain("$(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("@(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("%(", code, StringComparison.Ordinal);

        foreach ((string name, string after, string file) in new[]
        {
            ("_AsmPackageBuildDepsLocalPaths_Test_Lib", "GenerateBuildDependencyFile", "$(ProjectDepsFilePath)"),
            ("_AsmPackagePublishDepsLocalPaths_Test_Lib", "GeneratePublishDependencyFile", "$(IntermediateDepsFilePath)"),
        })
        {
            System.Xml.Linq.XElement target = Assert.Single(project.Elements("Target"), e => (string?)e.Attribute("Name") == name);
            Assert.Equal(after, (string?)target.Attribute("AfterTargets"));
            string condition = (string?)target.Attribute("Condition") ?? "";
            Assert.Contains("VersionLessThan('$(NETCoreSdkVersion)', '11.0')", condition, StringComparison.Ordinal);
            Assert.Contains("'@(_AsmPackageMovedAll_Test_Lib)' != ''", condition, StringComparison.Ordinal);
            Assert.Equal(file, (string?)target.Element("_AsmPackageDepsLocalPaths_Test_Lib")!.Attribute("DepsFile"));
        }
    }

    /// <summary>
    /// A targets file that cannot be written gives ASM0061 at its path, and the task fails. Never
    /// raised by the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_reports_ASM0061_when_the_targets_cannot_be_written()
    {
        string output = _folder.Write("Test.Lib.targets", "<Project />");
        var task = new AsmWritePackageConsumerTargets { BuildEngine = _engine, PackageId = "Test.Lib", OutputPath = output };

        bool result;
        using (TestFolder.Lock(output))
        {
            result = task.Execute();
        }

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0061", error.Code);
        Assert.Equal(output, error.File);
    }

    /// <summary>
    /// A package with bindings also serves F# consumers: the tokens target runs for C# and F#
    /// alike, an F# consumer's DefineConstants gains the package's five layout symbols from the
    /// resolved settings, the two settings F# cannot follow warn ASM0150, and an F# target of the
    /// package's own takes the F# baseline out when AsmGenerateBindings is false.
    /// </summary>
    [Fact]
    public void It_writes_the_FSharp_consumers_symbols_and_switch()
    {
        var task = new AsmWritePackageConsumerTargets
        {
            BuildEngine = _engine,
            PackageId = "Test.Add",
            PackageVersion = "1.0.0",
            BindingsLibrary = "add",
            BindingsNamespace = "Add",
            BindingsTokenPrefix = "asmbindings_Test_Add_",
            BindingsApiFile = "build/bindings/add.api.json",
            BindingsGenerator = "build/bindings/AsmFoundation.Sdk.Bindings.dll",
            BindingsGeneratorVersion = "1.0.0",
            OutputPath = _folder.File("build", "Test.Add.targets"),
        };

        Assert.True(task.Execute());
        Assert.Empty(_engine.Errors);
        string targets = File.ReadAllText(task.OutputPath);
        Assert.Contains("('$(Language)' == 'C#' or '$(Language)' == 'F#')", targets, StringComparison.Ordinal);
        Assert.Contains(
            "<DefineConstants>$(DefineConstants);asmbindings_Test_Add_NESTING_$(_AsmBindingsNesting_Test_Add);asmbindings_Test_Add_KIND_$(_AsmBindingsClassKind_Test_Add);" +
            "asmbindings_Test_Add_FUNCTIONS_$(_AsmBindingsDefaultBindings_Test_Add);asmbindings_Test_Add_VIRTUAL_$(_AsmBindingsVirtual_Test_Add);asmbindings_Test_Add_SEALED_$(_AsmBindingsSealed_Test_Add)</DefineConstants>",
            targets, StringComparison.Ordinal);
        Assert.Equal(2, targets.Split("Code=\"ASM0150\"").Length - 1);
        Assert.Contains("<Target Name=\"_AsmPackageFSharpBindings_Test_Add\" AfterTargets=\"RunProduceContentAssets\"", targets, StringComparison.Ordinal);
        Assert.Contains("'%(Compile.Filename)%(Compile.Extension)' == 'add.fs'", targets, StringComparison.Ordinal);
    }

    /// <summary>
    /// A package with native files puts them into the package of a .NET library that takes it with
    /// PrivateAssets="all" (OpenBugs OB-3, fixed 2026-11-28): the target joins
    /// TargetsForTfmSpecificContentInPackage, finds the private reference by the SDK's own rule for
    /// a private ProjectReference, lets only the first private framework pack (asking only the
    /// earlier ones, which may not reference the package at all), and keeps each file's folder in
    /// the package as the PackagePath. The end-to-end proof is
    /// Integration/GivenThatWeWantToEmbedAnAsmPackageInAWrapper.
    /// </summary>
    [Fact]
    public void It_writes_the_embedding_into_a_library_that_takes_the_package_privately()
    {
        var task = new AsmWritePackageConsumerTargets
        {
            BuildEngine = _engine,
            PackageId = "Test.Lib",
            PackageVersion = "1.0.0",
            LibraryNames = [new Microsoft.Build.Utilities.TaskItem("lib")],
            OutputPath = _folder.File("build", "Test.Lib.targets"),
        };

        Assert.True(task.Execute());
        string targets = File.ReadAllText(task.OutputPath);
        Assert.Contains("<TargetsForTfmSpecificContentInPackage>$(TargetsForTfmSpecificContentInPackage);_AsmPackageEmbed_Test_Lib</TargetsForTfmSpecificContentInPackage>", targets, StringComparison.Ordinal);
        Assert.Contains("<Target Name=\"_AsmPackageEmbedsHere_Test_Lib\" Returns=\"@(_AsmPackageEmbedHere_Test_Lib)\"", targets, StringComparison.Ordinal);
        Assert.Contains("'%(Identity)' == 'Test.Lib' and $([System.Text.RegularExpressions.Regex]::IsMatch('%(PackageReference.PrivateAssets)', '(?i)(^|;)\\s*all\\s*(;|$)'))", targets, StringComparison.Ordinal);
        Assert.Contains("'(?is);\\s*$(_AsmPackageEmbedPattern_Test_Lib)\\s*;.*$'", targets, StringComparison.Ordinal);
        // Unescaped, or the earlier frameworks' ";" stays "%3b" and makes one item ";net8.0;"
        // (measured 2026-11-28: both frameworks then packed the files, NU5118).
        Assert.Contains("<_AsmPackageEmbedEarlier_Test_Lib>$([MSBuild]::Unescape($([System.Text.RegularExpressions.Regex]::Replace(", targets, StringComparison.Ordinal);
        Assert.Contains("SkipNonexistentTargets=\"true\"", targets, StringComparison.Ordinal);
        Assert.Contains("PackagePath=\"$([System.Text.RegularExpressions.Regex]::Replace('%(_AsmPackageEmbedded_Test_Lib.PathInPackage)', '[^/]*$', ''))\"", targets, StringComparison.Ordinal);
    }

    /// <summary>
    /// A package that holds no runtimes/ file (MovesNativeFiles false: its consumers link a
    /// WebAssembly archive, and it is there for its bindings) embeds nothing anywhere.
    /// </summary>
    [Fact]
    public void It_writes_no_embedding_for_a_package_without_native_files()
    {
        var task = new AsmWritePackageConsumerTargets { BuildEngine = _engine, PackageId = "Test.Wasm", MovesNativeFiles = false, OutputPath = _folder.File("build", "Test.Wasm.targets") };

        Assert.True(task.Execute());
        Assert.DoesNotContain("_AsmPackageEmbed", File.ReadAllText(task.OutputPath), StringComparison.Ordinal);
    }

    /// <summary>
    /// A package with bindings turns a use of them below .NET 7 into ASM0151 (OpenBugs OB-6, fixed
    /// 2026-11-28): both marks of the API file are visible to the compiler; the target, after the
    /// tokens target resolved the namespace, searches the sources for its first part as a whole
    /// word, marks the API file with the project's framework and this package, and offers the
    /// generator assembly to the shared pick (a second candidate beside the generator's own
    /// switch). The end-to-end proof is Integration/GivenThatWeWantTheBindingsInANetStandardWrapper.
    /// </summary>
    [Fact]
    public void It_writes_the_check_of_the_bindings_below_dotnet_7()
    {
        var task = new AsmWritePackageConsumerTargets
        {
            BuildEngine = _engine,
            PackageId = "Test.Add",
            PackageVersion = "1.0.0",
            BindingsLibrary = "add",
            BindingsNamespace = "Add",
            BindingsTokenPrefix = "asmbindings_Test_Add_",
            BindingsApiFile = "build/bindings/add.api.json",
            BindingsGenerator = "build/bindings/AsmFoundation.Sdk.Bindings.dll",
            BindingsGeneratorVersion = "1.0.0",
            OutputPath = _folder.File("build", "Test.Add.targets"),
        };

        Assert.True(task.Execute());
        string targets = File.ReadAllText(task.OutputPath);
        Assert.Contains("<CompilerVisibleItemMetadata Include=\"AdditionalFiles\" MetadataName=\"AsmBindingsUnavailable\" />", targets, StringComparison.Ordinal);
        Assert.Contains("<CompilerVisibleItemMetadata Include=\"AdditionalFiles\" MetadataName=\"AsmBindingsOrigin\" />", targets, StringComparison.Ordinal);
        Assert.Contains("<Target Name=\"_AsmPackageBindingsUnavailable_Test_Add\" AfterTargets=\"RunProduceContentAssets\" DependsOnTargets=\"_AsmPackageBindingsTokens_Test_Add\"", targets, StringComparison.Ordinal);
        Assert.Contains("'$(_AsmBindingsActive_Test_Add)' != 'true'", targets, StringComparison.Ordinal);
        Assert.Contains("'\\b$(_AsmBindingsWord_Test_Add)\\b'", targets, StringComparison.Ordinal);
        Assert.Contains("AsmApiFile=\"true\" AsmBindingsUnavailable=\"$(TargetFramework)\" AsmBindingsOrigin=\"the package Test.Add\"", targets, StringComparison.Ordinal);
        Assert.Equal(2, targets.Split("<_AsmBindingsGeneratorCandidate Include=").Length - 1);
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();
}
