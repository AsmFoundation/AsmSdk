using Xunit;

namespace AsmSdk.Bindings.Tests;

/// <summary>
/// Compares generated text with an approved file of the project's Approved/ folder, as
/// dotnet/sdk's template tests compare with approved snapshots (dotnet-new.IntegrationTests):
/// a change to the generated C# fails until the approved file changes with it, in the same
/// commit, where a reviewer sees the diff.
/// </summary>
/// <remarks>
/// <c>ASMSDK_TEST_ACCEPT=1</c> writes the received text as the approved file instead of
/// comparing: run it once after an intended change, then review the files' diff before
/// committing. Line ends are LF on both sides, so a checkout's autocrlf changes nothing.
/// </remarks>
internal static class Approval
{
    /// <summary>The Approved/ folder of this project's sources, found by walking up from the test assembly.</summary>
    /// <exception cref="InvalidOperationException">The test assembly is not below the project's folder (thrown by the initializer).</exception>
    private static readonly string Folder = FindFolder();

    /// <summary>Checks a generated text against its approved file, or writes it under ASMSDK_TEST_ACCEPT=1.</summary>
    /// <param name="name">The approved file's name (the generator's hint name).</param>
    /// <param name="received">The generated text.</param>
    /// <exception cref="Xunit.Sdk.XunitException">There is no approved file, or the text differs from it.</exception>
    public static void Verify(string name, string received)
    {
        string approved = Path.Combine(Folder, name);
        string text = received.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (Environment.GetEnvironmentVariable("ASMSDK_TEST_ACCEPT") == "1")
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(approved, text);
            return;
        }

        Assert.True(File.Exists(approved), $"No approved file {name}: run with ASMSDK_TEST_ACCEPT=1, then review Approved/{name} before committing it");
        Assert.Equal(File.ReadAllText(approved).Replace("\r\n", "\n", StringComparison.Ordinal), text);
    }

    /// <summary>Walks up from the test assembly to the folder holding AsmSdk.Bindings.Tests.csproj.</summary>
    /// <returns>Its Approved/ subfolder.</returns>
    /// <exception cref="InvalidOperationException">No such folder above the test assembly.</exception>
    private static string FindFolder()
    {
        for (string? dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (File.Exists(Path.Combine(dir, "AsmSdk.Bindings.Tests.csproj")))
            {
                return Path.Combine(dir, "Approved");
            }
        }

        throw new InvalidOperationException($"No AsmSdk.Bindings.Tests.csproj above {AppContext.BaseDirectory}");
    }
}
