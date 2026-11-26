using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Publish;

/// <summary>
/// Publishing again, mirroring dotnet/sdk's GivenThatWeWantToPublishIncrementally
/// (Microsoft.NET.Publish.Tests): a second publish with no change runs no tool and leaves the
/// published file alone, and a changed source reaches the publish folder.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToPublishIncrementally(SdkUnderTest sdk)
{
    /// <summary>
    /// A second publish with no change assembles and links nothing (no tool command line at
    /// normal verbosity, IncrementalBuildTests.ToolRun) and does not copy the library again (no
    /// "Copying file from" line for it, which MSBuild's Copy task writes at normal verbosity).
    /// </summary>
    /// <remarks>
    /// The copy is judged from the log, not from the published file's time stamp: the publish
    /// copy is PreserveNewest (Inputs/Outputs by time stamp), so a stamp set back by the test
    /// makes the file older than its source and rightly copied again (measured: the first
    /// version of this test did that), and a copy can keep the source's own stamp (it does on
    /// Windows), so an unchanged stamp would not prove that nothing was copied.
    /// </remarks>
    [Fact]
    public void It_publishes_again_without_assembling_or_copying()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64" });
        var publish = new PublishCommand(sdk, asset);
        CommandResult first = publish.Execute("-r", "linux-x64", "-v:n").ShouldPass();
        // The control: the first publish did copy the library, and said so in this shape.
        Assert.Contains(first.StdOut.Split('\n'), line => line.Contains("Copying file from", StringComparison.Ordinal) && line.Contains("libadd.so", StringComparison.Ordinal));

        CommandResult again = publish.Execute("-r", "linux-x64", "-v:n").ShouldPass();

        Assert.Empty(IncrementalBuildTests.ToolRun.Matches(again.StdOut).Select(m => m.Value));
        Assert.DoesNotContain(again.StdOut.Split('\n'), line => line.Contains("Copying file from", StringComparison.Ordinal) && line.Contains("libadd.so", StringComparison.Ordinal));
    }

    /// <summary>
    /// A changed source is assembled, linked and published: the published library's bytes
    /// change. (The function now subtracts; the bytes differ in the instruction alone.)
    /// </summary>
    [Fact]
    public void It_publishes_a_changed_source()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64" });
        var publish = new PublishCommand(sdk, asset);
        publish.Execute("-r", "linux-x64").ShouldPass();
        string published = asset.Path("bin", "Release", "freestanding", "linux-x64", "publish", "libadd.so");
        byte[] before = File.ReadAllBytes(published);

        // ARG1d/ARG2d: the 32-bit forms asmsdk.inc defines (edi/esi, or ecx/edx on Windows).
        asset.WithFile("add.asm", TestAsmProject.AddIntsNasm.Replace("lea     eax, [ARG1 + ARG2]", "mov     eax, ARG1d\n    sub     eax, ARG2d", StringComparison.Ordinal));
        publish.Execute("-r", "linux-x64").ShouldPass();

        Assert.NotEqual(before, File.ReadAllBytes(published));
    }
}
