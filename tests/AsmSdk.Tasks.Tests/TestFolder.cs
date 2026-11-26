namespace AsmSdk.Tasks.Tests;

/// <summary>
/// A temporary folder of one test's own, deleted with the test: where a task under test reads
/// and writes files (dotnet/sdk's task tests use Path.GetTempFileName the same way).
/// </summary>
/// <remarks>
/// Under the system's temp folder, not the repository: these tests run in parallel and need
/// nothing of the checkout's, so each gets a fresh folder no other test can see.
/// </remarks>
internal sealed class TestFolder : IDisposable
{
    /// <summary>Creates a fresh, empty folder.</summary>
    public TestFolder() => Path = Directory.CreateTempSubdirectory("asmsdk-tasks-").FullName;

    /// <summary>The folder's full path.</summary>
    public string Path { get; }

    /// <summary>A path inside the folder (the file need not exist).</summary>
    /// <param name="parts">The path's parts below the folder.</param>
    /// <returns>The full path.</returns>
    public string File(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    /// <summary>Writes a file inside the folder and returns its path.</summary>
    /// <param name="relativePath">The file, relative to the folder.</param>
    /// <param name="content">Its content.</param>
    /// <returns>The file's full path.</returns>
    public string Write(string relativePath, string content)
    {
        string file = File(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        System.IO.File.WriteAllText(file, content);
        return file;
    }

    /// <summary>
    /// Opens a file of the folder exclusively until the returned stream is disposed: any other
    /// open fails with an IOException, which is how these tests make a task's read or write
    /// fail on every OS (Windows enforces the sharing mode; .NET emulates it with advisory locks
    /// on Linux and macOS).
    /// </summary>
    /// <param name="file">The file (created if missing).</param>
    /// <returns>The open stream; dispose it to release the file.</returns>
    public static FileStream Lock(string file) => new(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    /// <summary>Deletes the folder and everything in it.</summary>
    /// <remarks>Never throws: a file a failed test left open stays behind in the temp folder rather than masking the test's own failure.</remarks>
    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
