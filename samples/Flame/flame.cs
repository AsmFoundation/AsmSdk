#:project Profiler/Profiler.asmproj
#:property PublishAot=false

// flame.cs - runs a .NET program under the profiler next to this file, and draws one piece of its work.
//
//   dotnet run flame.cs                                              the shop next to this file, one search
//   dotnet run flame.cs -- <program> <method> [<page>] [--first]     a program of your own
//     <program>   a project's folder, or a program that is built: app.dll, app.exe
//     <method>    part of a method's name. The picture shows the work around it: in a web application, one request
//     <page>      in a web application, the page to ask for, 5,000 times: search/tea
//                 Without one, use the program as you like, and then end it
//     --first     the first time the method ran, not the last
//
// The first line above builds the profiler, and puts it where this program finds it.
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

const int Often = 5000;                                 // by then .NET has optimized what runs in every request
string here = Path.GetDirectoryName((string)AppContext.GetData("EntryPointFilePath")!)!;
bool first = args.Contains("--first");
string[] words = [.. args.Where(word => word != "--first")];
if (words.Length == 0) words = [Path.Combine(here, "Shop"), "Catalog.Search", "search/tea"];
if (words.Length is < 2 or > 3)
{
    Console.Error.WriteLine("usage: dotnet run flame.cs -- <program> <method> [<page>] [--first]");
    return 2;
}

string file = Path.GetFullPath("app.flame");
File.Delete(file);
Console.CancelKeyPress += (_, press) => press.Cancel = true;        // Ctrl+C ends the watched program, and then comes the picture
Uri? site = words.Length == 3 ? new Uri($"http://127.0.0.1:{FreePort()}") : null;
using (Process program = Start(words[0], file, site))
{
    if (site is not null)
    {
        await Visit(program, new Uri(site, words[2]), first ? 1 : Often);
        program.Kill(entireProcessTree: true);          // no goodbye: the notes are in the file all the same
    }

    program.WaitForExit();
}

if (!File.Exists(file))
{
    Console.Error.WriteLine("flame: nothing was noted. The profiler watches x64 programs on .NET 10 or later.");
    return 1;
}

var notes = new Notes(Take(file));
if (notes.Find(words[1], first) is not { } piece)
{
    Console.Error.WriteLine($"flame: no finished call of a method like \"{words[1]}\" is in the notes");
    return 1;
}

List<Call> calls = notes.Read(piece);
Dictionary<int, int> used = calls.Select(c => c.Method).Distinct().Select((method, n) => (method, n)).ToDictionary(x => x.method, x => x.n);
Draw("flame.html");

Console.WriteLine($"{calls.Count:N0} calls of {used.Count:N0} methods in {calls[0].Length / 1000.0:N1} microseconds, {calls.Max(c => c.Depth) + 1} deep: flame.html");
var own = calls.Where(c => !Regex.IsMatch(notes.Names[c.Method], @"^(System|Microsoft|Interop|Internal)\b")).GroupBy(c => Notes.Readable(notes.Names[c.Method]));
foreach (var group in own.OrderByDescending(g => g.Sum(c => (long)c.Length)).Take(8))
{
    Console.WriteLine($"{group.Count(),8:N0} x {group.Key,-44}{group.Sum(c => (long)c.Length) / 1000.0,10:N1} microseconds");
}

return 0;

// Starts the program with the three variables that make .NET load a profiler, and one that says where the notes
// go. A project is built and started by "dotnet run", which hands the variables to the program alone: the dotnet
// command is a .NET program too, and would otherwise be watched as well.
static Process Start(string program, string notes, Uri? site)
{
    string library = ((string)AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES")!).Split(Path.PathSeparator)
        .Select(folder => Path.Combine(folder, OperatingSystem.IsWindows() ? "Profiler.dll" : "libProfiler.so")).First(File.Exists);
    var variables = new Dictionary<string, string>
    {
        ["CORECLR_ENABLE_PROFILING"] = "1",
        ["CORECLR_PROFILER"] = "{F1A3E000-0000-4000-8000-000000000001}",
        ["CORECLR_PROFILER_PATH"] = library,
        ["FLAME_FILE"] = notes,
    };
    if (site is not null) variables["ASPNETCORE_URLS"] = site.GetLeftPart(UriPartial.Authority);
    if (Directory.Exists(program))
    {
        Console.WriteLine($"building {Path.GetFileName(Path.TrimEndingDirectorySeparator(program))}, and starting it");
        return Process.Start("dotnet", ["run", "--project", program, "-c", "Release", "--no-launch-profile", .. variables.SelectMany(v => new[] { "-e", $"{v.Key}={v.Value}" })]);
    }

    ProcessStartInfo start = program.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? new("dotnet", [program]) : new(program);
    foreach ((string name, string value) in variables) start.Environment[name] = value;
    return Process.Start(start)!;
}

// A port on this machine that nothing listens on.
static int FreePort()
{
    using var probe = new TcpListener(IPAddress.Loopback, 0);
    probe.Start();
    return ((IPEndPoint)probe.LocalEndpoint).Port;
}

// Asks for one page again and again, and shows the last answer. A program that is still starting refuses at first.
static async Task Visit(Process program, Uri page, int times)
{
    using var visitor = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    var waited = Stopwatch.StartNew();
    string? answer = null;
    while (answer is null)
    {
        try
        {
            answer = await visitor.GetStringAsync(page);
        }
        catch (HttpRequestException refused) when (refused.StatusCode is null && !program.HasExited && waited.Elapsed < TimeSpan.FromMinutes(2))
        {
            await Task.Delay(50);
        }
    }

    for (int i = 1; i < times; i++) answer = await visitor.GetStringAsync(page);
    Console.WriteLine($"asked for {page.PathAndQuery} {(times == 1 ? "once" : $"{times:N0} times")}: {(answer.Length > 60 ? answer[..60] + "..." : answer)}");
}

// Reads the notes and deletes their file, which is 150 MB. Windows lets go of the file of a program that was
// killed a moment after the program is gone.
static byte[] Take(string file)
{
    for (int tries = 0; ; tries++)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(file);
            File.Delete(file);
            return bytes;
        }
        catch (IOException) when (tries < 100)
        {
            Thread.Sleep(50);
        }
    }
}

// Writes the picture as one page that needs no other file: the calls, and viewer.js, which draws them.
void Draw(string page)
{
    string data = JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["length"] = calls[0].Length,
        ["names"] = used.Keys.Select(method => Notes.Readable(notes.Names[method])).ToArray(),
        ["calls"] = calls.SelectMany(c => new[] { used[c.Method], c.Depth, c.Start, c.Length }).ToArray(),
    }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    File.WriteAllText(page, $$"""
        <!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>{{words[1]}}</title>
        <style>body { margin: 0; background: #041716; color: #cfe8e1; font: 14px system-ui }</style>
        <div id="flame"></div><script>{{File.ReadAllText(Path.Combine(here, "viewer.js"))}}
        flame(document.querySelector("#flame"), {{data.Replace("</", "<\\/")}});</script>
        """);
}

/// <summary>One note: 16 bytes, written by on_call or on_return in flame.asm.</summary>
/// <param name="Time">The processor's clock.</param>
/// <param name="Mark">Where the method's name is in the file. Bit 30 is set when this is a return; one from 0 ends the innermost open call, whichever that is.</param>
/// <param name="Thread">A number that no other running thread has.</param>
readonly record struct Note(ulong Time, uint Mark, uint Thread);

/// <summary>A stretch of one ring that begins with a call and ends with its return.</summary>
/// <param name="Ring">The ring. Other threads may write to it too.</param>
/// <param name="From">The number of the call's note.</param>
/// <param name="To">The number of the return's note.</param>
/// <param name="Thread">Whose notes to read in between.</param>
/// <param name="Time">When it returned, by the processor's clock.</param>
readonly record struct Piece(int Ring, long From, long To, uint Thread, ulong Time);

/// <summary>One call with its times in nanoseconds. The calls it made follow it, with a greater depth.</summary>
/// <param name="Method">The number of its name in <see cref="Notes.Names"/>.</param>
/// <param name="Depth">0 for the outermost call of the piece of work.</param>
/// <param name="Start">Nanoseconds since that one began.</param>
/// <param name="Length">Nanoseconds until it returned. The profiler's own time is in it, some 30 for each call.</param>
readonly record struct Call(int Method, int Depth, int Start, int Length);

/// <summary>The file of notes, read back. A thread writes to one ring only, so the rings can be read one after another.</summary>
sealed class Notes
{
    const int NotesAt = 16 << 20, Rings = 8, Ring = 1 << 20, CountersAt = 1024;     // as in flame.asm
    const uint Returned = 1u << 30;

    readonly byte[] file;
    readonly double nanoseconds;                                    // in one tick of the processor's clock
    readonly Dictionary<string, int> numbers = [];
    readonly Dictionary<uint, int> places = [];

    /// <summary>The full names of the methods seen so far, by number.</summary>
    public List<string> Names { get; } = [];

    /// <summary>Opens the notes. The names are read when they are needed.</summary>
    /// <param name="file">The whole file.</param>
    /// <exception cref="InvalidDataException">The profiler did not write it, or the program ended before its first method ran.</exception>
    public Notes(byte[] file)
    {
        this.file = file;
        if (file.Length < NotesAt || !file.AsSpan(0, 4).SequenceEqual("FLAM"u8)) throw new InvalidDataException("not a file of notes");
        ReadOnlySpan<ulong> head = MemoryMarshal.Cast<byte, ulong>(file.AsSpan(0, 48));
        if (head[4] <= head[2]) throw new InvalidDataException("the program ended before it began");
        nanoseconds = (head[5] - head[3]) * 100.0 / (head[4] - head[2]);
    }

    /// <summary>How many notes a ring has been given, the ones that were overwritten since included.</summary>
    long Count(int ring) => MemoryMarshal.Read<long>(file.AsSpan(CountersAt + 128 * ring));

    /// <summary>One note of a ring, by its number.</summary>
    Note At(int ring, long i) => MemoryMarshal.Read<Note>(file.AsSpan(NotesAt + 16 * (ring * Ring + (int)(i & (Ring - 1)))));

    /// <summary>Finds the work around a method: the outermost call below the thread pool's loop, or on the thread.</summary>
    /// <param name="wanted">A part of the method's name, upper and lower case as they are.</param>
    /// <param name="first">The earliest one still in the notes instead of the latest.</param>
    /// <returns>The work, or null when no such method has returned while its notes were kept.</returns>
    public Piece? Find(string wanted, bool first)
    {
        Piece? best = null;
        var named = new Dictionary<int, bool>();                    // method: is it one that was asked for
        for (int ring = 0; ring < Rings; ring++)
        {
            var threads = new Dictionary<uint, List<(int Method, long Note)>>();
            var marked = new Dictionary<uint, int>();               // thread: how deep the work starts that holds it
            for (long i = Math.Max(0, Count(ring) - Ring); i < Count(ring); i++)
            {
                Note note = At(ring, i);
                if (!threads.TryGetValue(note.Thread, out var stack)) threads[note.Thread] = stack = [];
                int method = Number(note.Mark & ~Returned);
                if ((note.Mark & Returned) == 0)
                {
                    stack.Add((method, i));
                    if (!named.TryGetValue(method, out bool asked)) named[method] = asked = Readable(Names[method]).Contains(wanted, StringComparison.Ordinal);
                    if (asked && !marked.ContainsKey(note.Thread))
                    {
                        int outer = stack.FindLastIndex(f => Names[f.Method] == "System.Threading.ThreadPoolWorkQueue.Dispatch") + 1;
                        marked[note.Thread] = Math.Min(outer, stack.Count - 1);
                    }

                    continue;
                }

                int at = note.Mark == Returned ? stack.Count - 1 : stack.FindLastIndex(f => f.Method == method);
                if (at < 0) continue;                               // its call is older than the oldest note
                if (marked.TryGetValue(note.Thread, out int depth) && at <= depth)
                {
                    if (at == depth && (best is null || (first ? note.Time < best.Value.Time : note.Time > best.Value.Time)))
                    {
                        best = new Piece(ring, stack[at].Note, i, note.Thread, note.Time);
                    }

                    marked.Remove(note.Thread);
                }

                stack.RemoveRange(at, stack.Count - at);
            }
        }

        return best;
    }

    /// <summary>Reads one piece of work as a list of calls, each before the calls it made.</summary>
    /// <param name="piece">What <see cref="Find"/> found.</param>
    /// <returns>The calls. The first one is the outermost.</returns>
    public List<Call> Read(Piece piece)
    {
        ulong zero = At(piece.Ring, piece.From).Time;
        var calls = new List<Call>();
        var open = new Stack<int>();
        for (long i = piece.From; i <= piece.To; i++)
        {
            Note note = At(piece.Ring, i);
            if (note.Thread != piece.Thread) continue;
            int method = Number(note.Mark & ~Returned), time = (int)((note.Time - zero) * nanoseconds);
            if ((note.Mark & Returned) == 0)
            {
                calls.Add(new Call(method, open.Count, time, 0));
                open.Push(calls.Count - 1);
                continue;
            }

            while (open.Count > 0)
            {
                int at = open.Pop();
                calls[at] = calls[at] with { Length = time - calls[at].Start };
                if (note.Mark == Returned || calls[at].Method == method) break;
            }
        }

        return calls;
    }

    /// <summary>The number of the name at a place in the file. .NET asks for a method's name again each time it compiles the method, so one name may stand in several places.</summary>
    int Number(uint place)
    {
        if (places.TryGetValue(place, out int number)) return number;
        string name = place == 0 ? "?" : Name((int)place);          // 0: the room for names was used up
        if (!numbers.TryGetValue(name, out number))
        {
            numbers[name] = number = Names.Count;
            Names.Add(name);
        }

        return places[place] = number;
    }

    /// <summary>Reads a name as name_method wrote it: the method, its type, the types around that one.</summary>
    string Name(int at)
    {
        var parts = new List<string>();
        while (true)
        {
            ReadOnlySpan<char> rest = MemoryMarshal.Cast<byte, char>(file.AsSpan(at, 2048));
            int end = rest.IndexOf('\0');
            if (end <= 0) break;
            parts.Add(rest[..end].ToString());
            at += 2 * end + 2;
        }

        return parts.Count == 1 ? parts[0] : string.Join('+', parts.Skip(1).Reverse()) + "." + parts[0];
    }

    /// <summary>Turns the compiler's names back into yours: <c>Shop+&lt;Search&gt;d__4.MoveNext</c> is the async method <c>Shop.Search</c>.</summary>
    /// <param name="name">A full name as the profiler wrote it.</param>
    /// <returns>The name a person would use.</returns>
    public static string Readable(string name)
    {
        if (!name.Contains('`') && !name.Contains('<')) return name;
        name = Regex.Replace(name, @"`\d+", "");
        name = Regex.Replace(name, @"^(.*)\+<([^>]*)>d__\d+\.MoveNext$", "$1.$2 (async)");
        name = Regex.Replace(name, @"\+<>c(__DisplayClass\d+_\d+)?\.<+([^>]*?)>?\$?>b__.*$", ".$2 (lambda)");
        return name.Replace("<Main>$", "Main").Replace(".Main> (lambda)", ".Main (lambda)");
    }
}
