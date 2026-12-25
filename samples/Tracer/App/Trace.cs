using System.Runtime.InteropServices;

namespace Samples.Tracing;

/// <summary>
/// One call of an assembly function, with the way that each of its numbers took. Use it in a test when a
/// shuffle gives the wrong result: <see cref="Mistakes"/> names the line that lost a number, and
/// <see cref="Save"/> leaves a picture of the whole run behind.
/// </summary>
/// <remarks>
/// It follows 32-bit numbers through memory and the sixteen xmm registers, and knows them by their value. So the
/// numbers have to differ, and the function has to move them and not calculate with them: sorting, transposing,
/// packing. x64 on Windows and Linux.
/// </remarks>
public sealed class Trace
{
    private Trace(string library, string function, Recording recording, Listing source, IReadOnlyList<NumberPath> paths)
    {
        Library = library;
        Function = function;
        Recording = recording;
        Source = source;
        Paths = paths;
    }

    /// <summary>The library's name, as it was given.</summary>
    public string Library { get; }

    /// <summary>The function's name, as it was given.</summary>
    public string Function { get; }

    /// <summary>Every instruction that ran, with the registers before it.</summary>
    public Recording Recording { get; }

    /// <summary>The function's source, by line.</summary>
    public Listing Source { get; }

    /// <summary>The ways: one for each number, or two when a number came back twice.</summary>
    public IReadOnlyList<NumberPath> Paths { get; }

    /// <summary>How many of the numbers are in memory at the end, wherever they are there.</summary>
    public int Arrived => Paths.Where(path => path.LostAt < 0).Select(path => path.Number).Distinct().Count();

    /// <summary>One sentence for each instruction that wrote over the last copy of a number. None when all of them arrived.</summary>
    public IReadOnlyList<string> Mistakes =>
        [.. Paths.Where(path => path.LostAt >= 0).GroupBy(path => path.LostAt).OrderBy(lost => lost.Key).Select(lost =>
        {
            int line = Source.LineOf(Recording.Offset(lost.Key));
            return $"line {line}: {Source.Code(line)} wrote over {string.Join(", ", lost.Select(path => path.Number))}, at {Recording.Text(lost.Key)}";
        })];

    /// <summary>Calls a function once, one instruction at a time, and follows its numbers.</summary>
    /// <param name="library">The library's name without its extension. The project that calls this has to reference it.</param>
    /// <param name="function">The function's name. It gets one argument, a pointer to the numbers.</param>
    /// <param name="numbers">Up to 32 numbers that all differ. The function works on a copy.</param>
    /// <returns>What happened.</returns>
    /// <exception cref="ArgumentException">Too many numbers, or two that are equal.</exception>
    /// <exception cref="PlatformNotSupportedException">The process is not x64, or neither on Windows nor on Linux.</exception>
    /// <exception cref="DllNotFoundException">There is no such library beside the program.</exception>
    /// <exception cref="EntryPointNotFoundException">The library has no such function.</exception>
    /// <exception cref="InvalidOperationException">The function ran more than 100,000 instructions.</exception>
    /// <exception cref="IOException">The listing of the library is not in the folder <c>listings</c> beside the program.</exception>
    public static Trace Of(string library, string function, params int[] numbers)
    {
        if (numbers.Length is 0 or > 32) throw new ArgumentException("it follows 1 to 32 numbers", nameof(numbers));
        if (numbers.Distinct().Count() < numbers.Length) throw new ArgumentException("it knows the numbers by their value, so no two may be equal", nameof(numbers));
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64 || !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux()))
        {
            throw new PlatformNotSupportedException("the tracer runs in x64 processes on Windows and Linux");
        }

        nint address = NativeLibrary.GetExport(NativeLibrary.Load(library, typeof(Trace).Assembly, null), function);
        string system = OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";
        var source = new Listing(Path.Combine(AppContext.BaseDirectory, "listings", $"{library}.{system}.lst"), function);
        var recording = new Recording(address, [.. numbers]);
        return new Trace(library, function, recording, source, NumberPath.Follow(recording, numbers));
    }

    /// <summary>Writes the run as one HTML page: the picture, the source and the registers, with a slider through time.</summary>
    /// <param name="file">Where to. A file that is there is replaced.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public void Save(string file) => File.WriteAllText(file, Report.Write(Recording, Source, Paths, $"{Library}: {Function}"));
}
