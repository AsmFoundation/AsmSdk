namespace AsmSdk.Tasks.Tests;

/// <summary>
/// The AsmSdk checkout these tests run from, for the tests that read the SDK's sources and
/// docs (the ASM code registry, the surface baseline) rather than run a task.
/// </summary>
internal static class Repository
{
    /// <summary>The repository root (the folder that holds AsmSdk.slnx), found by walking up from the test assembly.</summary>
    /// <exception cref="InvalidOperationException">The test assembly is not inside an AsmSdk checkout (thrown by the initializer).</exception>
    public static string Root { get; } = FindRoot();

    /// <summary>A path below the repository root.</summary>
    /// <param name="parts">The path's parts.</param>
    /// <returns>The full path.</returns>
    public static string Path(params string[] parts) => System.IO.Path.Combine([Root, .. parts]);

    /// <summary>The files of a folder with one of the given extensions, at any depth, without build outputs.</summary>
    /// <param name="folder">The folder, relative to the root.</param>
    /// <param name="extensions">The extensions, with their dots (".cs", ".targets").</param>
    /// <returns>The files' full paths, in ordinal order.</returns>
    /// <remarks>bin/, obj/ and DocFX's _site/ are skipped: they hold copies of the sources, not sources.</remarks>
    public static IEnumerable<string> Files(string folder, params string[] extensions) =>
        Directory.EnumerateFiles(Path(folder), "*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(System.IO.Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Where(f => !System.IO.Path.GetRelativePath(Root, f).Replace('\\', '/').Split('/')
                .Any(part => part is "bin" or "obj" or "_site"))
            .Order(StringComparer.Ordinal);

    /// <summary>A path relative to the root, with forward slashes, for messages.</summary>
    /// <param name="path">A full path inside the repository.</param>
    /// <returns>The relative path.</returns>
    public static string Relative(string path) => System.IO.Path.GetRelativePath(Root, path).Replace('\\', '/');

    /// <summary>Walks up from the test assembly's folder to the folder that holds AsmSdk.slnx.</summary>
    /// <returns>The repository root.</returns>
    /// <exception cref="InvalidOperationException">No AsmSdk.slnx above the test assembly.</exception>
    private static string FindRoot()
    {
        for (string? dir = AppContext.BaseDirectory; dir is not null; dir = System.IO.Path.GetDirectoryName(dir))
        {
            if (File.Exists(System.IO.Path.Combine(dir, "AsmSdk.slnx")))
            {
                return dir;
            }
        }

        throw new InvalidOperationException($"No AsmSdk.slnx above {AppContext.BaseDirectory}: run the tests from an AsmSdk checkout");
    }
}
