using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmWritePackageBindings, which writes the C# bindings baseline a package carries for its .NET
/// consumers (every layout, chosen by NuGet tokens), tested in-process as dotnet/sdk tests its
/// file-writing tasks: what it says when the bindings cannot compile in a layout.
/// </summary>
public sealed class GivenAnAsmWritePackageBindings : IDisposable
{
    /// <summary>The folder of the API file and the written baseline.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>
    /// Two functions whose C# names collide (add_ints and addInts are both AddInts): every
    /// layout that puts them in one class would not compile for a consumer (ASM0143 there), so
    /// the packer gets the warning ASM0148 for each such layout, naming the package and the
    /// layout, and the baseline is still written (with an #error in that layout). Never raised by
    /// the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_warns_ASM0148_for_names_that_collide()
    {
        var task = new AsmWritePackageBindings
        {
            BuildEngine = _engine,
            ApiFile = _folder.Write("add.api.json", Colliding),
            PackageId = "Test.Add",
            PackageVersion = "1.0.0",
            OutputPath = _folder.File("bindings", "add.cs.pp"),
        };

        Assert.True(task.Execute());

        Assert.NotEmpty(_engine.Warnings);
        Assert.All(_engine.Warnings, warning =>
        {
            Assert.Equal("ASM0148", warning.Code);
            Assert.Contains("in the package Test.Add", warning.Message, StringComparison.Ordinal);
        });
        Assert.Contains("#error ASM0143", File.ReadAllText(task.OutputPath), StringComparison.Ordinal);
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();

    /// <summary>
    /// The API file of a library "add" with add_ints and addInts, both int32_t (int32_t, int32_t),
    /// in the shape AsmReadApi writes (see <see cref="ApiFiles"/>).
    /// </summary>
    private const string Colliding = """
        {
          "format": 1,
          "library": "add",
          "runtimeIdentifier": "linux-x64",
          "functions": [
            {
              "name": "add_ints",
              "file": "add",
              "source": "add.asm",
              "fast": false,
              "prototype": "int32_t add_ints(int32_t a, int32_t b)",
              "returns": { "base": "int32_t", "const": false, "pointers": 0 },
              "parameters": [
                { "name": "a", "type": { "base": "int32_t", "const": false, "pointers": 0 } },
                { "name": "b", "type": { "base": "int32_t", "const": false, "pointers": 0 } }
              ]
            },
            {
              "name": "addInts",
              "file": "add",
              "source": "add.asm",
              "fast": false,
              "prototype": "int32_t addInts(int32_t a, int32_t b)",
              "returns": { "base": "int32_t", "const": false, "pointers": 0 },
              "parameters": [
                { "name": "a", "type": { "base": "int32_t", "const": false, "pointers": 0 } },
                { "name": "b", "type": { "base": "int32_t", "const": false, "pointers": 0 } }
              ]
            }
          ]
        }
        """;
}
