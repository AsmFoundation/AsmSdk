using System.Text.RegularExpressions;
using Xunit;

namespace AsmSdk.Tests.Infrastructure.TestFramework;

/// <summary>
/// Checks of a command's result, in the shape of dotnet/sdk's CommandResultAssertions
/// (<c>.Should().Pass().And.HaveStdOutContaining(...)</c>), written on xunit's Assert: every
/// check returns the result for the next one, and every failure shows the command's output.
/// </summary>
/// <remarks>
/// In-house rather than FluentAssertions, which dotnet/sdk uses: FluentAssertions 8 needs a
/// commercial licence, and these few checks are all the mirrored tests need.
/// </remarks>
public static class CommandResultAssertions
{
    /// <summary>Checks that the command succeeded (exit status 0).</summary>
    /// <param name="result">The command's result.</param>
    /// <returns>The same result, for the next check.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">It failed; the message holds the end of its output.</exception>
    public static CommandResult ShouldPass(this CommandResult result)
    {
        Assert.True(result.ExitCode == 0, $"Expected the command to pass; it exited with {result.ExitCode}:{Environment.NewLine}{result.Tail()}");
        return result;
    }

    /// <summary>Checks that the command failed (a non-zero exit status).</summary>
    /// <param name="result">The command's result.</param>
    /// <returns>The same result, for the next check.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">It passed.</exception>
    public static CommandResult ShouldFail(this CommandResult result)
    {
        Assert.True(result.ExitCode != 0, $"Expected the command to fail; it passed:{Environment.NewLine}{result.Tail()}");
        return result;
    }

    /// <summary>Checks that the command's standard output contains a text.</summary>
    /// <param name="result">The command's result.</param>
    /// <param name="text">The text (ordinal comparison).</param>
    /// <returns>The same result, for the next check.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">The output lacks it.</exception>
    public static CommandResult ShouldHaveStdOutContaining(this CommandResult result, string text)
    {
        Assert.True(result.StdOut.Contains(text, StringComparison.Ordinal), $"Expected the output to contain \"{text}\":{Environment.NewLine}{result.Tail()}");
        return result;
    }

    /// <summary>Checks that the command's standard output does not contain a text.</summary>
    /// <param name="result">The command's result.</param>
    /// <param name="text">The text (ordinal comparison).</param>
    /// <returns>The same result, for the next check.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">The output contains it.</exception>
    public static CommandResult ShouldNotHaveStdOutContaining(this CommandResult result, string text)
    {
        Assert.False(result.StdOut.Contains(text, StringComparison.Ordinal), $"Expected the output not to contain \"{text}\":{Environment.NewLine}{result.Tail()}");
        return result;
    }

    /// <summary>
    /// Checks that MSBuild reported a diagnostic code, as an error or a warning
    /// (<c>error ASM0041:</c>, <c>warning ASM0049:</c>), in either output stream.
    /// </summary>
    /// <param name="result">The command's result.</param>
    /// <param name="code">The code, such as ASM0041 or NETSDK1004.</param>
    /// <returns>The same result, for the next check.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">No such diagnostic was reported.</exception>
    public static CommandResult ShouldReport(this CommandResult result, string code)
    {
        Assert.True(Reports(result, code), $"Expected an error or warning {code}:{Environment.NewLine}{result.Tail()}");
        return result;
    }

    /// <summary>Checks that MSBuild reported no diagnostic with a code.</summary>
    /// <param name="result">The command's result.</param>
    /// <param name="code">The code.</param>
    /// <returns>The same result, for the next check.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">It was reported.</exception>
    public static CommandResult ShouldNotReport(this CommandResult result, string code)
    {
        Assert.False(Reports(result, code), $"Expected no error or warning {code}:{Environment.NewLine}{result.Tail()}");
        return result;
    }

    /// <summary>Whether the output holds MSBuild's "error CODE:" or "warning CODE:" for a code.</summary>
    /// <param name="result">The command's result.</param>
    /// <param name="code">The code.</param>
    /// <returns>True when either stream has it.</returns>
    /// <remarks>Whole-word match: ASM004 must not match ASM0041.</remarks>
    private static bool Reports(CommandResult result, string code) =>
        Regex.IsMatch(result.Output, $@"\b(error|warning) {Regex.Escape(code)}\b");
}

/// <summary>
/// Checks of an output folder, in the shape of dotnet/sdk's DirectoryInfoAssertions
/// (<c>outputDirectory.Should().OnlyHaveFiles(...)</c>).
/// </summary>
public static class FolderAssertions
{
    /// <summary>
    /// Checks that a folder holds exactly these files, at any depth: nothing missing, nothing
    /// more. The strictest output check, which makes a stray file a failure.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="files">The files, relative to it, with forward slashes.</param>
    /// <exception cref="Xunit.Sdk.XunitException">The folder does not exist, or its files differ (the message lists both sides).</exception>
    public static void ShouldOnlyHaveFiles(this DirectoryInfo folder, params string[] files)
    {
        Assert.True(folder.Exists, $"Expected the folder {folder.FullName} to exist");
        Assert.Equal(files.Order(StringComparer.Ordinal), Files(folder));
    }

    /// <summary>Checks that a folder holds these files, at any depth (others may be there too).</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="files">The files, relative to it, with forward slashes.</param>
    /// <exception cref="Xunit.Sdk.XunitException">A file is missing (the message lists what is there).</exception>
    public static void ShouldHaveFiles(this DirectoryInfo folder, params string[] files)
    {
        List<string> present = folder.Exists ? Files(folder) : [];
        string[] missing = files.Where(f => !present.Contains(f)).ToArray();
        Assert.True(missing.Length == 0, $"{folder.FullName} lacks {string.Join(", ", missing)}; it holds: {string.Join(", ", present)}");
    }

    /// <summary>Checks that a folder holds none of these files (it may not exist at all).</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="files">The files, relative to it, with forward slashes.</param>
    /// <exception cref="Xunit.Sdk.XunitException">One of them is there.</exception>
    public static void ShouldNotHaveFiles(this DirectoryInfo folder, params string[] files)
    {
        List<string> present = folder.Exists ? Files(folder) : [];
        string[] found = files.Where(present.Contains).ToArray();
        Assert.True(found.Length == 0, $"{folder.FullName} should not hold {string.Join(", ", found)}");
    }

    /// <summary>Every file below a folder, relative to it, with forward slashes, in ordinal order.</summary>
    /// <param name="folder">The folder (it must exist).</param>
    /// <returns>The files.</returns>
    private static List<string> Files(DirectoryInfo folder) =>
        folder.EnumerateFiles("*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(folder.FullName, f.FullName).Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToList();
}
