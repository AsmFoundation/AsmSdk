using System.Text.Json;
using System.Xml.Linq;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Publish;

/// <summary>
/// PublishItemsOutputGroup of an asm project, mirroring dotnet/sdk's PublishItemsOutputGroupTests
/// (Microsoft.NET.Publish.Tests): the output group that IDEs and packaging tools (publish
/// profiles, container and installer builds) read to learn what a publish would copy, without
/// publishing. It must name what dotnet publish copies.
/// </summary>
/// <remarks>
/// Asked of one RID's build (RuntimeIdentifier set), as dotnet/sdk's test asks a RID-specific
/// app. The RID outer build has no publish files of its own (it publishes each RID into its own
/// folder) and its group is empty, where <c>dotnet publish</c> of the same build publishes every
/// RID: <c>OpenBugs.Publish.cs</c> holds that as a known bug.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class PublishItemsOutputGroupTests(SdkUnderTest sdk)
{
    /// <summary>
    /// The group lists the library and the project's files marked for publish, each with the
    /// TargetPath publish gives it, and nothing else: not the C header, the API file or a file
    /// the build alone copies.
    /// </summary>
    [Fact]
    public void It_lists_what_publish_copies()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64" })
            .WithFile("pub.txt", "published")
            .WithFile("never.txt", "copied, not published")
            .WithProjectChanges(project => project.Root!.Add(new XElement("ItemGroup",
                new XElement("None", new XAttribute("Update", "pub.txt"), new XAttribute("CopyToPublishDirectory", "PreserveNewest")),
                new XElement("None", new XAttribute("Update", "never.txt"), new XAttribute("CopyToOutputDirectory", "PreserveNewest"), new XAttribute("CopyToPublishDirectory", "Never")))));

        CommandResult result = sdk.DotnetIn(asset.ProjectFolder,
            ["msbuild", asset.ProjectFile, "-restore", "-t:PublishItemsOutputGroup", "-p:RuntimeIdentifier=linux-x64", "-p:Configuration=Release",
             "-getTargetResult:PublishItemsOutputGroup"]).ShouldPass();

        Assert.Equal(["libadd.so", "pub.txt"], TargetPaths(result.StdOut, "PublishItemsOutputGroup"));
    }

    /// <summary>The TargetPath of each item a target returned, from -getTargetResult's JSON.</summary>
    /// <param name="json">The command's standard output: the JSON document alone.</param>
    /// <param name="target">The target's name.</param>
    /// <returns>The TargetPath values with "/" separators, sorted.</returns>
    /// <exception cref="JsonException">The output is not JSON (MSBuild wrote something else).</exception>
    /// <exception cref="KeyNotFoundException">The target's result or its items are missing.</exception>
    internal static string[] TargetPaths(string json, string target)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement result = document.RootElement.GetProperty("TargetResults").GetProperty(target);
        Assert.Equal("Success", result.GetProperty("Result").GetString());
        return result.GetProperty("Items").EnumerateArray()
            .Select(item => item.GetProperty("TargetPath").GetString()!.Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToArray();
    }
}
