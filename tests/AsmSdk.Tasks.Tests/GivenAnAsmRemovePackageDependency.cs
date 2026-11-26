using System.IO.Compression;
using System.Xml.Linq;
using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmRemovePackageDependency, which takes the SDK's own implicit reference out of a packed
/// asm package's nuspec (a consumer must not depend on the SDK package), tested on packages
/// made here: the dependency removed, the packages left alone, the package that cannot be
/// rewritten (ASM0050).
/// </summary>
public sealed class GivenAnAsmRemovePackageDependency : IDisposable
{
    /// <summary>A nuspec with the SDK's dependency and another one, in two framework groups.</summary>
    private const string Nuspec = """
        <?xml version="1.0" encoding="utf-8"?>
        <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
          <metadata>
            <id>Test.Lib</id>
            <version>1.0.0</version>
            <dependencies>
              <group targetFramework="libc">
                <dependency id="AsmFoundation.Sdk" version="0.4.0" />
                <dependency id="Test.Other" version="1.0.0" />
              </group>
              <group targetFramework="freestanding">
                <dependency id="AsmFoundation.Sdk" version="0.4.0" />
              </group>
            </dependencies>
          </metadata>
        </package>
        """;

    /// <summary>The folder of the packages.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>
    /// The dependency goes from every group; another dependency stays; a group left empty is
    /// written as NuGet writes one.
    /// </summary>
    [Fact]
    public void It_removes_the_dependency_from_every_group()
    {
        string package = Package("Test.Lib.1.0.0.nupkg", Nuspec);

        Assert.True(Run(package));

        XNamespace ns = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd";
        XElement[] groups = ReadNuspec(package).Descendants(ns + "group").ToArray();
        Assert.Equal(["Test.Other"], groups[0].Elements(ns + "dependency").Select(d => (string?)d.Attribute("id")));
        Assert.Empty(groups[1].Nodes());
    }

    /// <summary>Symbol packages, other files and packages that do not exist are not touched, and are no error.</summary>
    [Fact]
    public void It_skips_symbol_packages_other_files_and_missing_packages()
    {
        string symbols = Package("Test.Lib.1.0.0.symbols.nupkg", Nuspec);
        string other = _folder.Write("Test.Lib.1.0.0.txt", "not a package");

        Assert.True(Run(symbols, other, _folder.File("Missing.1.0.0.nupkg")));

        Assert.Contains("AsmFoundation.Sdk", ReadNuspec(symbols).ToString(), StringComparison.Ordinal);
        Assert.Empty(_engine.Errors);
    }

    /// <summary>
    /// A package that cannot be rewritten (no nuspec, not a zip, locked) gives ASM0050 at its
    /// path. Never raised by the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    /// <param name="state">"no nuspec", "not a zip" or "locked".</param>
    [Theory]
    [InlineData("no nuspec")]
    [InlineData("not a zip")]
    [InlineData("locked")]
    public void It_reports_ASM0050_when_a_package_cannot_be_rewritten(string state)
    {
        string package = state switch
        {
            "no nuspec" => Package("Test.Lib.1.0.0.nupkg", null),
            "not a zip" => _folder.Write("Test.Lib.1.0.0.nupkg", "not a zip"),
            _ => Package("Test.Lib.1.0.0.nupkg", Nuspec),
        };

        bool result;
        using (state == "locked" ? TestFolder.Lock(package) : null)
        {
            result = Run(package);
        }

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0050", error.Code);
        Assert.Equal(package, error.File);
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();

    /// <summary>Makes a package in the test's folder: a zip with the nuspec at its root and one file.</summary>
    /// <param name="fileName">The package's file name.</param>
    /// <param name="nuspec">The nuspec's text, or null for a package without one.</param>
    /// <returns>The package's path.</returns>
    private string Package(string fileName, string? nuspec)
    {
        string path = _folder.File(fileName);
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        if (nuspec is not null)
        {
            using StreamWriter writer = new(zip.CreateEntry("Test.Lib.nuspec").Open());
            writer.Write(nuspec);
        }

        using (StreamWriter content = new(zip.CreateEntry("runtimes/linux-x64/native/libtest.so").Open()))
        {
            content.Write("ELF");
        }

        return path;
    }

    /// <summary>The nuspec inside a package.</summary>
    /// <param name="package">The package.</param>
    /// <returns>The nuspec's XML.</returns>
    private static XDocument ReadNuspec(string package)
    {
        using ZipArchive zip = ZipFile.OpenRead(package);
        using Stream stream = zip.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal)).Open();
        return XDocument.Load(stream);
    }

    /// <summary>Runs the task on packages, for the SDK's own dependency.</summary>
    /// <param name="packages">The package files.</param>
    /// <returns>What Execute returned.</returns>
    private bool Run(params string[] packages) => new AsmRemovePackageDependency
    {
        BuildEngine = _engine,
        // FullPath is the metadata the task reads: a TaskItem computes it from its item spec.
        Packages = packages.Select(p => (ITaskItem)new TaskItem(p)).ToArray(),
        DependencyId = "AsmFoundation.Sdk",
    }.Execute();
}
