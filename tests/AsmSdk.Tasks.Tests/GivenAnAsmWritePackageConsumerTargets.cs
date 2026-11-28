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

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();
}
