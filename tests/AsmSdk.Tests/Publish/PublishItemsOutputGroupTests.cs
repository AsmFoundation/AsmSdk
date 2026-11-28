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
/// app, and of the RID outer build (no RuntimeIdentifier), whose dotnet publish publishes each
/// RID into its own folder: there the group lists every RID's files under that folder. Before
/// 2026-11-28 the outer build's group was empty.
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

    /// <summary>
    /// Asked of the RID outer build, the group lists each RID's files under the RID's folder
    /// (<c>linux-x64/libadd.so</c>, <c>win-x64/add.dll</c>, and each RID's copy of a file marked
    /// for publish), and exactly the files that <c>dotnet publish</c> of the same project then
    /// writes: the same relative paths, and each item's OutputPath is where the file was
    /// published.
    /// </summary>
    /// <remarks>
    /// The regression test of the empty group (found 2026-11-26; OpenBugs OB-1 of the
    /// dotnet-integration plan until this fix, whose reproduction is a regression test now too:
    /// <see cref="GivenThatWeWantThePublishItemsOfEveryRuntimeIdentifier"/>): IDE publish
    /// profiles, installer projects and packaging tools read the group to learn what a publish
    /// copies, so for a project with several RIDs they published nothing. The publish runs after
    /// the query, which builds nothing, so the comparison is with a publish of the project as it
    /// stands.
    /// </remarks>
    [Fact]
    public void It_lists_every_runtime_identifiers_files_under_its_folder_in_the_outer_build()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64;win-x64" })
            .WithFile("pub.txt", "published")
            .WithProjectChanges(project => project.Root!.Add(new XElement("ItemGroup",
                new XElement("None", new XAttribute("Update", "pub.txt"), new XAttribute("CopyToPublishDirectory", "PreserveNewest")))));

        CommandResult result = sdk.DotnetIn(asset.ProjectFolder,
            ["msbuild", asset.ProjectFile, "-restore", "-t:PublishItemsOutputGroup", "-p:Configuration=Release",
             "-getTargetResult:PublishItemsOutputGroup"]).ShouldPass();
        string[] listed = TargetPaths(result.StdOut, "PublishItemsOutputGroup");
        Assert.Equal(["linux-x64/libadd.so", "linux-x64/pub.txt", "win-x64/add.dll", "win-x64/pub.txt"], listed);

        new PublishCommand(sdk, asset).Execute().ShouldPass();
        string publish = asset.Path("bin", "Release", "freestanding", "publish");
        string[] published = Directory.GetFiles(publish, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(publish, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(published, listed);
        // A relative OutputPath is the project's (PublishDir is relative to it by default).
        Assert.All(OutputPaths(result.StdOut, "PublishItemsOutputGroup"), item =>
            Assert.Equal(Path.GetFullPath(Path.Combine(publish, item.TargetPath)), Path.GetFullPath(item.OutputPath, asset.ProjectFolder)));
    }

    /// <summary>The TargetPath of each item a target returned, from -getTargetResult's JSON.</summary>
    /// <remarks>
    /// Internal, not private: <see cref="GivenThatWeWantThePublishItemsOfEveryRuntimeIdentifier"/>
    /// reads the same group, and one parser keeps both tests comparing the same normalized paths.
    /// </remarks>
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

    /// <summary>The TargetPath and OutputPath of each item a target returned, from -getTargetResult's JSON.</summary>
    /// <param name="json">The command's standard output: the JSON document alone.</param>
    /// <param name="target">The target's name.</param>
    /// <returns>Each item's two paths as MSBuild gave them (OS separators, OutputPath absolute or relative to the project).</returns>
    /// <exception cref="JsonException">The output is not JSON (MSBuild wrote something else).</exception>
    /// <exception cref="KeyNotFoundException">The target's result, its items or an item's OutputPath are missing.</exception>
    private static (string TargetPath, string OutputPath)[] OutputPaths(string json, string target)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement result = document.RootElement.GetProperty("TargetResults").GetProperty(target);
        Assert.Equal("Success", result.GetProperty("Result").GetString());
        return result.GetProperty("Items").EnumerateArray()
            .Select(item => (item.GetProperty("TargetPath").GetString()!, item.GetProperty("OutputPath").GetString()!))
            .ToArray();
    }
}
