using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Evaluation;

/// <summary>
/// The items an .asmproj gets from its folder without listing them, mirroring dotnet/sdk's
/// GivenThereAreDefaultItems (Microsoft.NET.Build.Tests), which reads the default Compile, None
/// and EmbeddedResource items with GetValuesCommand. Here: asm sources are Compile items,
/// everything else is a None item, build outputs are neither.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThereAreDefaultItems(SdkUnderTest sdk)
{
    /// <summary>
    /// .asm and .s files at any depth are Compile items; an include file, a note and a props
    /// file are None items, as in a .csproj where what is not compiled is still the project's;
    /// files under bin/ and obj/ are neither.
    /// </summary>
    [Fact]
    public void It_compiles_asm_sources_and_lists_every_other_file_as_none()
    {
        var project = new TestAsmProject { Name = "Lib" };
        project.Files["add.asm"] = TestAsmProject.AddIntsNasm;
        project.Files["add.s"] = TestAsmProject.AddIntsGnu;
        project.Files["extra/more.asm"] = "; more x64 code\n";
        project.Files["include/macros.inc"] = "; macros\n";
        project.Files["notes.txt"] = "notes\n";
        project.Files["bin/stale.asm"] = "; a build output, not a source\n";
        project.Files["obj/generated.s"] = "// a build output, not a source\n";
        TestAsset asset = sdk.CreateTestProject(project);

        Assert.Equal(["add.asm", "add.s", "extra/more.asm"], Identities(sdk, asset, "Compile"));
        string[] none = Identities(sdk, asset, "None");
        Assert.Contains("include/macros.inc", none);
        Assert.Contains("notes.txt", none);
        Assert.DoesNotContain(none, file => file.StartsWith("bin/", StringComparison.Ordinal) || file.StartsWith("obj/", StringComparison.Ordinal));
    }

    /// <summary>
    /// EnableDefaultCompileItems=false (.NET's switch, which the SDK uses since 0.4.0) leaves
    /// Compile to the project: no source is picked up from the folder.
    /// </summary>
    [Fact]
    public void It_picks_up_no_source_when_default_compile_items_are_off()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", Properties = { ["EnableDefaultCompileItems"] = "false" } });

        Assert.Empty(Identities(sdk, asset, "Compile"));
    }

    /// <summary>The items of a type, as relative paths with forward slashes, in ordinal order.</summary>
    /// <param name="sdk">The SDK under test.</param>
    /// <param name="asset">The project.</param>
    /// <param name="itemType">The item type.</param>
    /// <returns>Each item's identity.</returns>
    private static string[] Identities(SdkUnderTest sdk, TestAsset asset, string itemType) =>
        new GetValuesCommand(sdk, asset, itemType, GetValuesCommand.ValueType.Item).GetItems()
            .Select(item => item["Identity"].Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToArray();
}
