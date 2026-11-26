using System.Xml.Linq;
using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmWriteToolSettings, which writes the DotnetToolSettings.xml of an asm program packed as a
/// .NET tool, mirroring dotnet/sdk's GivenAGenerateToolsSettingsFile
/// (Microsoft.NET.Build.Tasks.Tests): the settings file for each kind of tool, and the failure
/// to write it.
/// </summary>
public sealed class GivenAnAsmWriteToolSettings : IDisposable
{
    /// <summary>The folder the settings are written to.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>
    /// A program's command runs as an executable (Runner="executable", the .NET 10 tool format
    /// for a native command), in UTF-8 without a byte-order mark and with LF line ends.
    /// </summary>
    [Fact]
    public void It_writes_an_executable_command()
    {
        var task = new AsmWriteToolSettings { BuildEngine = _engine, CommandName = "asm-hello", EntryPoint = "asm-hello", OutputPath = _folder.File("DotnetToolSettings.xml") };

        Assert.True(task.Execute());

        byte[] bytes = File.ReadAllBytes(task.OutputPath);
        Assert.NotEqual(0xEF, bytes[0]);
        Assert.DoesNotContain((byte)'\r', bytes);
        XElement command = XDocument.Load(task.OutputPath).Root!.Element("Commands")!.Element("Command")!;
        Assert.Equal("asm-hello", (string?)command.Attribute("Name"));
        Assert.Equal("executable", (string?)command.Attribute("Runner"));
        Assert.Equal("2", (string?)XDocument.Load(task.OutputPath).Root!.Attribute("Version"));
    }

    /// <summary>
    /// A tool with a package per RID lists them (RuntimeIdentifierPackages), so dotnet tool
    /// install picks the machine's own package.
    /// </summary>
    [Fact]
    public void It_lists_the_package_of_each_rid()
    {
        var linux = new TaskItem("linux-x64");
        linux.SetMetadata("PackageId", "asm-hello.linux-x64");
        var task = new AsmWriteToolSettings { BuildEngine = _engine, CommandName = "asm-hello", OutputPath = _folder.File("DotnetToolSettings.xml"), RuntimeIdentifierPackages = [linux] };

        Assert.True(task.Execute());

        XElement package = Assert.Single(XDocument.Load(task.OutputPath).Root!.Element("RuntimeIdentifierPackages")!.Elements("RuntimeIdentifierPackage"));
        Assert.Equal("linux-x64", (string?)package.Attribute("RuntimeIdentifier"));
        Assert.Equal("asm-hello.linux-x64", (string?)package.Attribute("Id"));
    }

    /// <summary>
    /// Settings that cannot be written give ASM0052 at their path, and the task fails. Never
    /// raised by the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_reports_ASM0052_when_the_settings_cannot_be_written()
    {
        string output = _folder.Write("DotnetToolSettings.xml", "<old />");
        var task = new AsmWriteToolSettings { BuildEngine = _engine, CommandName = "asm-hello", OutputPath = output };

        bool result;
        using (TestFolder.Lock(output))
        {
            result = task.Execute();
        }

        Assert.False(result);
        Assert.Equal("ASM0052", Assert.Single(_engine.Errors).Code);
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();
}
