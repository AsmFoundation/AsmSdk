using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Samples.Live;

/// <summary>
/// The assembly behind the picture: builds the scene's project when its source is saved and swaps
/// the new code in when the program asks for it.
/// </summary>
/// <remarks>
/// <para>
/// The builds run on a thread of their own while the old code goes on drawing. The swap happens
/// only in <see cref="TakeNewVersion"/>, which the drawing loop calls between two frames: at that
/// moment nobody is inside the old library, so it can be unloaded.
/// </para>
/// <para>
/// Each version is loaded from a copy with a name of its own. Windows locks a library that is
/// loaded, so the next build could not write over it, and every system would answer a second
/// load of the same path with the code it already has.
/// </para>
/// </remarks>
internal sealed unsafe class Scene : IDisposable
{
    private readonly string folder;
    private readonly string temporary = Directory.CreateTempSubdirectory("asmsdk-live-").FullName;
    private readonly FileSystemWatcher watcher;
    private readonly AutoResetEvent saved = new(false);
    private readonly Stopwatch clock = Stopwatch.StartNew();

    /// <summary>What the last build made, until the drawing loop takes it: a path, or an error's text.</summary>
    /// <remarks>One reference, written by the building thread and exchanged by the drawing one, so no lock is needed.</remarks>
    private Build? finished;
    private nint library;
    private int built;

    /// <summary>Starts watching a scene's folder and asks for its first build.</summary>
    /// <param name="folder">The folder of the scene's .asmproj and sources.</param>
    /// <exception cref="ArgumentException">The folder does not exist.</exception>
    public Scene(string folder)
    {
        this.folder = folder;
        watcher = new FileSystemWatcher(folder, "*.asm");
        // Editors save in different ways: some write the file, some write another one and rename it.
        watcher.Changed += (_, _) => saved.Set();
        watcher.Created += (_, _) => saved.Set();
        watcher.Renamed += (_, _) => saved.Set();
        watcher.EnableRaisingEvents = true;
        saved.Set();
        new Thread(BuildWhenSaved) { IsBackground = true, Name = "scene builds" }.Start();
    }

    /// <summary>Draws one frame: scene.asm's scene_frame. Null until the first build succeeds.</summary>
    /// <value>pixels, width (a multiple of four), height, state: see scene.asm for what each holds.</value>
    public delegate* unmanaged<uint*, int, int, float*, void> Frame { get; private set; }

    /// <summary>How many versions have been drawn, the current one included; 0 before the first.</summary>
    public int Version { get; private set; }

    /// <summary>The time from the save that made the current version to its first frame, zero for the first version.</summary>
    public TimeSpan Delay { get; private set; }

    /// <summary>The assembler's first message when the last save did not build, otherwise null.</summary>
    /// <remarks>The version before it stays on the screen, so a typo costs nothing.</remarks>
    public string? Error { get; private set; }

    /// <summary>
    /// Swaps in the version a build has finished since the last call, if there is one. Call it
    /// between two frames, never while <see cref="Frame"/> may be running.
    /// </summary>
    /// <returns>True when the picture or <see cref="Error"/> changed.</returns>
    /// <exception cref="DllNotFoundException">The new library cannot be loaded.</exception>
    /// <exception cref="EntryPointNotFoundException">The new version no longer exports scene_frame.</exception>
    public bool TakeNewVersion()
    {
        if (Interlocked.Exchange(ref finished, null) is not { } next) return false;
        Error = next.Error;
        if (next.Library is null) return true;

        nint old = library;
        library = NativeLibrary.Load(next.Library);
        Frame = (delegate* unmanaged<uint*, int, int, float*, void>)NativeLibrary.GetExport(library, "scene_frame");
        if (old != 0) NativeLibrary.Free(old);
        if (++Version > 1) Delay = clock.Elapsed - next.Saved;
        return true;
    }

    /// <summary>Stops watching, unloads the code and deletes the copies.</summary>
    public void Dispose()
    {
        watcher.Dispose();
        Frame = null;
        if (library != 0) NativeLibrary.Free(library);
        // A build that is still running may write one more file; leaving it in the temporary folder is harmless.
        try { Directory.Delete(temporary, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>The building thread: one build per save, or one for several saves that came during a build.</summary>
    private void BuildWhenSaved()
    {
        while (true)
        {
            saved.WaitOne();
            TimeSpan at = clock.Elapsed;
            Thread.Sleep(15);                                // one save raises several events
            saved.Reset();
            Interlocked.Exchange(ref finished, Run(at));
        }
    }

    /// <summary>Builds the scene for this machine and copies the library out.</summary>
    /// <param name="at">When the source was saved, on <see cref="clock"/>.</param>
    /// <returns>The copy's path, or the first error of the build.</returns>
    private Build Run(TimeSpan at)
    {
        string rid = Platform();
        // -r builds this machine's platform alone; what the other three would add is only time.
        var start = new ProcessStartInfo("dotnet", ["build", folder, "-c", "Release", "-r", rid, "-v:q", "-nologo", "-tl:off"]) { RedirectStandardOutput = true };
        if (built > 0) start.ArgumentList.Add("--no-restore");
        using Process build = Process.Start(start)!;
        string output = build.StandardOutput.ReadToEnd();
        build.WaitForExit();
        if (build.ExitCode != 0)
        {
            string line = output.Split('\n').FirstOrDefault(l => l.Contains(": error ", StringComparison.Ordinal))?.Trim() ?? output.Trim();
            // "…/scene.asm(74,1): error NASM: message [the project]": the file's name is enough.
            int end = line.LastIndexOf(" [", StringComparison.Ordinal), begin = line.IndexOf("scene.asm", StringComparison.Ordinal);
            return new Build(null, line[Math.Max(begin, 0)..(end > begin ? end : line.Length)], at);
        }

        string file = OperatingSystem.IsWindows() ? "scene.dll" : OperatingSystem.IsMacOS() ? "libscene.dylib" : "libscene.so";
        string copy = Path.Combine(temporary, $"{++built}-{file}");
        File.Copy(Path.Combine(folder, "bin", "Release", "freestanding", rid, file), copy);
        return new Build(copy, null, at);
    }

    /// <summary>The runtime identifier the scene is built for: this process's own platform.</summary>
    /// <returns>One of Scene.asmproj's RuntimeIdentifiers.</returns>
    /// <exception cref="PlatformNotSupportedException">The process is not x64, and scene.asm is.</exception>
    private static string Platform()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            throw new PlatformNotSupportedException($"scene.asm is x64 assembly, and this is an {RuntimeInformation.ProcessArchitecture} process: run it with an x64 .NET");
        }

        return OperatingSystem.IsWindows() ? "win-x64" : OperatingSystem.IsMacOS() ? "osx-x64"
            : RuntimeInformation.RuntimeIdentifier.Contains("musl", StringComparison.Ordinal) ? "linux-musl-x64" : "linux-x64";
    }

    /// <summary>What one build made.</summary>
    /// <param name="Library">The copy to load, or null when the build failed.</param>
    /// <param name="Error">The first error, or null.</param>
    /// <param name="Saved">When the source was saved.</param>
    private sealed record Build(string? Library, string? Error, TimeSpan Saved);
}
