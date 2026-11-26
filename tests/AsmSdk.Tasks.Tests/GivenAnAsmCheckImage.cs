using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmCheckImage, which checks a linked PE or Mach-O image for the fixups its loader would
/// apply wrongly (ASM0080, ASM0081, proven end to end by CrossPlatformTests with real images),
/// tested here on the inputs no build produces: an image that cannot be read, and a file that
/// is not an image at all (ASM0082).
/// </summary>
public sealed class GivenAnAsmCheckImage : IDisposable
{
    /// <summary>The folder of the images.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>ELF images need no check (the linker rejects what the check looks for): Linux passes without reading the file.</summary>
    [Fact]
    public void It_checks_nothing_for_linux()
    {
        var task = new AsmCheckImage { BuildEngine = _engine, ImagePath = _folder.File("missing.so"), Os = "Linux" };

        Assert.True(task.Execute());
        Assert.Empty(_engine.Errors);
    }

    /// <summary>
    /// An image that cannot be read (missing, locked) gives ASM0082 at its path. Never raised by
    /// the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    /// <param name="os">The image's OS: Windows (PE) or MacOS (Mach-O).</param>
    /// <param name="state">"missing" or "locked".</param>
    [Theory]
    [InlineData("Windows", "missing")]
    [InlineData("Windows", "locked")]
    [InlineData("MacOS", "missing")]
    public void It_reports_ASM0082_when_the_image_cannot_be_read(string os, string state)
    {
        string image = state == "missing" ? _folder.File("lib.dll") : _folder.Write("lib.dll", "MZ");

        bool result;
        using (state == "locked" ? TestFolder.Lock(image) : null)
        {
            result = new AsmCheckImage { BuildEngine = _engine, ImagePath = image, Os = os }.Execute();
        }

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0082", error.Code);
        Assert.Equal(image, error.File);
    }

    /// <summary>
    /// A file that is not a well-formed image gives ASM0082 rather than a verdict, with the
    /// reason: no MZ signature, a PE cut short (the readers' bounds checks), no Mach-O magic.
    /// </summary>
    /// <param name="os">Windows (PE32+) or MacOS (64-bit Mach-O).</param>
    /// <param name="content">The file's text.</param>
    /// <param name="reason">The words the message must hold.</param>
    [Theory]
    [InlineData("Windows", "not an image at all", "it is not a PE image")]
    [InlineData("Windows", "MZ", "it is not a PE image")]
    [InlineData("MacOS", "not an image at all", "it is not a 64-bit Mach-O image")]
    public void It_reports_ASM0082_for_a_file_that_is_not_an_image(string os, string content, string reason)
    {
        string image = _folder.Write("lib.bin", content);

        AssertAsm0082(new AsmCheckImage { BuildEngine = _engine, ImagePath = image, Os = os }, reason);
    }

    /// <summary>
    /// A DOS header whose PE offset points at its own start finds no PE signature there: ASM0082
    /// says so.
    /// </summary>
    [Fact]
    public void It_reports_ASM0082_for_a_pe_without_its_signature()
    {
        // 64 bytes, "MZ", e_lfanew (offset 0x3C) = 0: the bytes there are "MZ", not "PE\0\0".
        byte[] header = new byte[0x40];
        header[0] = (byte)'M';
        header[1] = (byte)'Z';
        string image = _folder.File("lib.dll");
        File.WriteAllBytes(image, header);

        AssertAsm0082(new AsmCheckImage { BuildEngine = _engine, ImagePath = image, Os = "Windows" }, "it has no PE signature");
    }

    /// <summary>
    /// A PE cut short after its DOS header (the PE offset points past the end of the file) ends
    /// in the readers' bounds checks: ASM0082 says the image is not well formed, never a verdict
    /// on fixups it could not read.
    /// </summary>
    [Fact]
    public void It_reports_ASM0082_for_a_pe_cut_short()
    {
        byte[] header = new byte[0x40];
        header[0] = (byte)'M';
        header[1] = (byte)'Z';
        header[0x3C] = 0x40;
        string image = _folder.File("lib.dll");
        File.WriteAllBytes(image, header);

        AssertAsm0082(new AsmCheckImage { BuildEngine = _engine, ImagePath = image, Os = "Windows" }, "it is not a well-formed PE32+ image");
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();

    /// <summary>Runs the task and checks it failed with ASM0082 alone, giving a reason.</summary>
    /// <param name="task">The task, ready to execute.</param>
    /// <param name="reason">The words the message must hold.</param>
    private void AssertAsm0082(AsmCheckImage task, string reason)
    {
        Assert.False(task.Execute());
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0082", error.Code);
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }
}
