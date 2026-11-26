using System.Xml.Linq;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// Each setting the SDK replaced with a .NET name, alone in a project of its own: its error code,
/// the ASM0108 summary that stops the build, and the replacement the message shows with the old
/// value. In the spirit of dotnet/sdk's per-property Build.Tests: ProjectRuleTests (in place)
/// proves all thirteen together in one build of tests/projects/OldNames; here each fails on its
/// own, so a setting whose check broke cannot hide behind another's.
/// </summary>
/// <remarks>
/// The owner's rule (no backward compatibility): an old name is an error that shows the new one,
/// never an alias. The build stops before restore takes the project's packages
/// (_AsmCheckProject), so each row costs one evaluation.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToUseReplacedSettings(SdkUnderTest sdk)
{
    /// <summary>
    /// The replaced setting fails the build with its own code, then ASM0108, and the message
    /// shows the replacement.
    /// </summary>
    /// <param name="code">The setting's error code.</param>
    /// <param name="kind">"property" or "item".</param>
    /// <param name="name">The old property or item name.</param>
    /// <param name="value">Its value (or the item's Include).</param>
    /// <param name="replacement">Text the message must hold: the new name with the old value.</param>
    [Theory]
    [InlineData("ASM0100", "property", "AsmLibraryName", "old", "<AssemblyName>old</AssemblyName>")]
    [InlineData("ASM0101", "property", "AsmRuntime", "Libc", "<TargetFramework>libc</TargetFramework>")]
    [InlineData("ASM0102", "property", "AsmDefineConstants", "FOO", "<DefineConstants>$(DefineConstants);FOO</DefineConstants>")]
    [InlineData("ASM0103", "item", "AsmDefine", "BAR=1", "<DefineConstants>$(DefineConstants);BAR=1</DefineConstants>")]
    [InlineData("ASM0104", "property", "AsmDebugInfo", "true", "<DebugSymbols>true</DebugSymbols>")]
    [InlineData("ASM0105", "property", "AsmEntryPoint", "my_entry", "<StartupObject>my_entry</StartupObject>")]
    [InlineData("ASM0106", "property", "AsmLinkFlags", "-z defs", "AsmLinkFlags was: -z defs")]
    [InlineData("ASM0107", "property", "AsmOutputKind", "Executable", "OutputType")]
    [InlineData("ASM0109", "item", "AsmLinkLibrary", "libold.a", "<NativeLibrary Include=\"libold.a\" />")]
    [InlineData("ASM0110", "item", "AsmSource", "extra/old-source.asm", "<Compile Include=\"extra/old-source.asm\" />")]
    [InlineData("ASM0111", "item", "AsmInclude", "../shared/old.inc", "<None Include=\"../shared/old.inc\" />")]
    [InlineData("ASM0112", "property", "EnableDefaultAsmItems", "true", "<EnableDefaultCompileItems>true</EnableDefaultCompileItems>")]
    public void It_fails_with_the_setting_s_code_and_its_replacement(string code, string kind, string name, string value, string replacement)
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Old" }, code);
        asset.WithProjectChanges(project =>
        {
            XNamespace ns = project.Root!.Name.Namespace;
            project.Root.Add(kind == "property"
                ? new XElement(ns + "PropertyGroup", new XElement(ns + name, value))
                : new XElement(ns + "ItemGroup", new XElement(ns + name, new XAttribute("Include", value))));
        });

        new BuildCommand(sdk, asset).Execute().ShouldFail()
            .ShouldReport(code)
            .ShouldReport("ASM0108")
            .ShouldHaveStdOutContaining(replacement)
            .ShouldNotHaveStdOutContaining("Old -> ");
    }
}
