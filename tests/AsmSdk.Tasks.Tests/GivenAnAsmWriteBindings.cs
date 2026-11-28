using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmWriteBindings without writing (WriteSources false: the mode of a project whose code switched
/// the generator on, and of the SDK's below-.NET-7 check, _AsmBindingsUnavailable): each API file
/// comes back with its library's AsmBindings item as metadata, and each library with the namespace
/// its baseline would have, the word the below-.NET-7 check searches the sources for before it
/// adds ASM0151's analyzer. Writing the baselines is tested end to end (BindingsTests, the
/// Integration chains).
/// </summary>
public sealed class GivenAnAsmWriteBindings : IDisposable
{
    /// <summary>The folder of the API files and the output.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>
    /// The namespace on each library: the AsmBindings item's when it names one (Acme.Calc for
    /// calc), else the library's import name with each dotted part in PascalCase (Demo.Native for
    /// demo.native), as the shape rules start it. Nothing is written, nothing logged, and the item's
    /// settings travel on its API file.
    /// </summary>
    [Fact]
    public void It_gives_each_library_its_namespace_without_writing()
    {
        string calc = _folder.Write("calc.api.json", Api("calc"));
        string native = _folder.Write("native.api.json", Api("demo.native"));
        var task = new AsmWriteBindings
        {
            BuildEngine = _engine,
            ApiFiles = [new TaskItem(calc), new TaskItem(native)],
            Settings = [new TaskItem("calc", new Dictionary<string, string> { ["Namespace"] = "Acme.Calc" })],
            OutputDirectory = _folder.File("obj", "AsmBindings"),
            WriteSources = false,
        };

        Assert.True(task.Execute());
        Assert.Empty(_engine.Errors);
        Assert.Empty(task.Sources);
        Assert.Equal(["calc", "demo.native"], task.Libraries.Select(library => library.ItemSpec));
        Assert.Equal(["Acme.Calc", "Demo.Native"], task.Libraries.Select(library => library.GetMetadata("Namespace")));
        ITaskItem annotated = Assert.Single(task.AnnotatedApiFiles, file => file.ItemSpec == calc);
        Assert.Equal("Acme.Calc", annotated.GetMetadata("AsmBindingsNamespace"));
    }

    /// <summary>An API file of one function, add_ints in add.asm, for a library of the given name.</summary>
    /// <param name="library">The library's import name.</param>
    /// <returns>The file's JSON, as AsmMergeApi writes it.</returns>
    private static string Api(string library) => $$"""
        {
          "format": 1,
          "library": "{{library}}",
          "functions": [
            {
              "name": "add_ints",
              "file": "add",
              "fast": false,
              "prototype": "int32_t add_ints(int32_t a, int32_t b)",
              "returns": { "base": "int32_t", "const": false, "pointers": 0 },
              "parameters": [
                { "name": "a", "type": { "base": "int32_t", "const": false, "pointers": 0 } },
                { "name": "b", "type": { "base": "int32_t", "const": false, "pointers": 0 } }
              ]
            }
          ]
        }
        """;

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();
}
