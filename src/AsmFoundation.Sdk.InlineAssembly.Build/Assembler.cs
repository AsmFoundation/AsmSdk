using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>The machine code of a project: one flat image for each system, and the key of the function in all of them that does nothing.</summary>
/// <param name="Windows">x64 for Windows; empty when no text is for it.</param>
/// <param name="SystemV">x64 for Linux and macOS; empty when no text is for them.</param>
/// <param name="Arm64">ARM64; empty when no text is for it.</param>
/// <param name="Key">The key of the last entry of each table.</param>
internal sealed record Images(byte[] Windows, byte[] SystemV, byte[] Arm64, ulong Key);

/// <summary>Turns the texts into one flat image for each system, with NASM and llvm-mc.</summary>
/// <remarks>
/// An image begins with a table that has eight numbers of four bytes for each place in C#, as AsmPiece in the package's AsmInside.cs
/// names them: where the function is, where the text itself is in it, how long that is, what it allows, how much room C#
/// leaves for it, where its key arrives, and the key. One more entry is for a function that does nothing.
/// </remarks>
/// <param name="tools">The folder with nasm and llvm-mc for this machine.</param>
/// <param name="work">Where the generated sources go. They stay there, for whoever wants to see what the assembler got.</param>
/// <param name="severities">What the project makes of the assemblers' warnings.</param>
internal sealed class Assembler(string tools, string work, Severities severities)
{
    /// <summary>The numbers of a table's entry.</summary>
    private const int Entry = 8;
    /// <summary>NASM's messages: a place in the generated source, a kind, and behind a warning its name.</summary>
    private static readonly Regex s_nasm = new(@"^.+?\((?<line>\d+)\) : (?<kind>warning|error|fatal|panic): (?<text>.*?)(?:\s*\[-w\+(?:error=)?(?<name>[a-z0-9-]+)\])?\s*$", RegexOptions.CultureInvariant);
    /// <summary>llvm-mc's messages. The column is one of the line with the registers in it, so it means nothing in C#.</summary>
    private static readonly Regex s_llvm = new(@"^.+?:(?<line>\d+):\d+: (?<kind>error|warning): (?<text>.*)$", RegexOptions.CultureInvariant);
    /// <summary>What NASM says about every label behind a mistake: without the line that it has refused they stand elsewhere than it had thought. Nobody could mend that.</summary>
    private static readonly Regex s_aftermath = new(@"changed during code generation \(offset", RegexOptions.CultureInvariant);
    /// <summary>The warnings that were passed on already. Windows' and Linux' version of a text are assembled at the same time, and both have the same to say about it.</summary>
    private readonly ConcurrentDictionary<(string Place, string Why), bool> _warned = new();
    /// <summary>Warnings that the project has declared to be errors. They stop the build when all assemblers are done: nobody wants to hear of them one by one.</summary>
    private readonly ConcurrentQueue<string> _grave = new();

    /// <summary>What an assembler has against some lines.</summary>
    /// <param name="errors">For each of them its place in C#, the reason, and what the assembler got.</param>
    private sealed class Refused(IReadOnlyList<(string Place, string Why, string Line)> errors) : Exception
    {
        /// <summary>For each of them its place in C#, the reason, and what the assembler got.</summary>
        public IReadOnlyList<(string Place, string Why, string Line)> Errors { get; } = errors;
    }

    /// <summary>All images at once.</summary>
    /// <remarks>It also decides for each place how much room C# has to leave there, and gives it its key. Until then nothing of the C# can be written.</remarks>
    /// <param name="sites">All places.</param>
    /// <returns>The images.</returns>
    /// <exception cref="AsmException">An assembler refused a text, or a text cannot stand in the middle of .NET's code; the message names the C# line.</exception>
    public Images Make(IReadOnlyList<Site> sites)
    {
        Task<byte[]>[] tasks = [.. AsmSpelling.Systems.Select(s => Task.Run(() => sites.Any(p => p.Versions.ContainsKey(s)) ? Image(sites, s) : []))];
        // All of them have to end before one of them may speak: its message would come in the middle of another build then.
        Task.WhenAll(tasks).ContinueWith(_ => { }, TaskScheduler.Default).Wait();
        Exception[] failures = [.. tasks.Where(t => t.IsFaulted).Select(t => t.Exception!.InnerException!)];
        if (failures.FirstOrDefault(f => f is not (AsmException or Refused)) is not null and var broken) throw new AggregateException(broken);
        // What is wrong on Windows and on Linux is one mistake, although the two have different registers in the line.
        string[] refused = [.. failures.OfType<Refused>().SelectMany(f => f.Errors).DistinctBy(e => (e.Place, e.Why)).Select(e => $"{e.Place}: error ASM0225: {e.Why}{e.Line}"), .. failures.OfType<AsmException>().SelectMany(f => f.Message.Split('\n')).Distinct()];
        if (refused.Length + _grave.Count > 0) throw new AsmException(string.Join('\n', [.. refused, .. _grave]));
        byte[][] images = [.. tasks.Select(t => t.Result)];
        string[] outside = [.. sites.SelectMany(p => p.Versions.Keys.Select(s => (Place: p, System: s, Why: p.Obstacle(s)))).Where(o => o.Why is not null).GroupBy(o => o.Place)
            .Select(g => $"{g.Key.File}({g.Key.Line}): error ASM0219: This text cannot stand in the middle of C#'s own machine code{(g.Count() < g.Key.Versions.Count ? $" on {AsmSpelling.Place(g.First().System)}" : "")}: {g.First().Why}").Distinct()];
        if (outside.Length > 0) throw new AsmException(string.Join('\n', outside));

        // C# is compiled once and has to leave room for the longest of a text's forms: sfence has 3 bytes, and ARM64's yield has 4.
        // A text without any instruction gets some, too, because they are what tells a call that may be taken out.
        foreach (Site site in sites) site.Spare = site.Bodies.Select(b => Math.Max(1, b.Key == AsmSystem.Arm64 ? b.Value.Length / 4 : (b.Value.Length + 2) / 3)).Max();
        return new Images(images[0], images[1], images[2], Number(sites, images));
    }

    /// <summary>One image, and what its texts look like: how long each one is, and whether it is the same wherever it lies.</summary>
    /// <remarks>
    /// The middle of .NET's code is another place than the image. So everything is assembled a second time with every text in
    /// another place. One that comes out different has asked for a certain place (align), or refers to something outside.
    /// </remarks>
    /// <param name="sites">All places. <see cref="Site.Bodies"/> is filled.</param>
    /// <param name="system">The system.</param>
    /// <returns>The image. The table's other numbers are still 0.</returns>
    /// <exception cref="AsmException">An assembler refused a text, or a text has an address in it that only fits one place in memory.</exception>
    private byte[] Image(IReadOnlyList<Site> sites, AsmSystem system)
    {
        Task<byte[]> other = Task.Run(() => Assemble(sites, system, "moved", 1, 0x10000));
        byte[] image;
        // Whatever the first one says, the second one says as well. It has to be over before anybody else touches its files.
        try { image = Assemble(sites, system, "", 0, 0); }
        finally { other.ContinueWith(_ => { }, TaskScheduler.Default).Wait(); }
        byte[] moved = other.Result;
        var odd = new List<Site>();
        foreach (Site site in sites.Where(s => s.Versions.ContainsKey(system)))
        {
            ReadOnlySpan<byte> here = Piece(image, site.Index), there = Piece(moved, site.Index);
            bool same = here.SequenceEqual(there);
            // The other images are made at the same time.
            lock (site.Bodies) site.Bodies[system] = (here.Length, same);
            if (!same) odd.Add(site);
        }
        // For ARM64 the object itself has said so already, see Taken.
        if (odd.Count == 0 || system == AsmSystem.Arm64) return image;

        // An address that is fixed when the text is assembled is wrong wherever else it runs, in the middle of .NET's code or not.
        byte[] far = Assemble(sites, system, "far", 0, 0x10000);
        foreach (Site site in odd)
            if (!Piece(image, site.Index).SequenceEqual(Piece(far, site.Index))) throw Fixed(site, "Take addresses with lea, and put distances into tables: dd .case1 - .table");
        return image;

        static ReadOnlySpan<byte> Piece(byte[] image, int index) => image.AsSpan(BitConverter.ToInt32(image, 4 * (Entry * index + 1)), BitConverter.ToInt32(image, 4 * (Entry * index + 2)));
    }

    /// <summary>The refusal of a text with an address that is right in one place only.</summary>
    /// <param name="site">The text's place.</param><param name="instead">What to write.</param><returns>The failure, for the caller to throw.</returns>
    private static AsmException Fixed(Site site, string instead) =>
        new($"{site.File}({site.Line}): error ASM0217: This text has an address in it that would only be right in one place in memory, and nobody knows yet where it will run. {instead}");

    /// <summary>Gives each place its key and completes the tables.</summary>
    /// <remarks>
    /// A key has to be a number that nobody else writes into a program. It comes from the images themselves, so that the same
    /// sources give the same assembly. Its lower half is the same for all places, for a quick search. No part of 16 bits is
    /// all zeros or all ones, because ARM64 takes a shorter way to such numbers, and the third part alone tells the places apart,
    /// because ARM64 has only that one where a call may be taken out.
    /// </remarks>
    /// <param name="sites">All places.</param><param name="images">The images in the order of <see cref="AsmSpelling.Systems"/>.</param>
    /// <returns>The key of the function that does nothing.</returns>
    /// <exception cref="AsmException">There are more places than such numbers.</exception>
    private static ulong Number(IReadOnlyList<Site> sites, byte[][] images)
    {
        // So many numbers of 16 bits do not exist, and the search for a free one gets slow long before that.
        const int Most = 40_000;
        if (sites.Count > Most) throw new AsmException($"{sites[Most].File}({sites[Most].Line}): error ASM0219: This text cannot stand in the middle of C#'s own machine code: a project can have {Most} of them at most. Part it in two");
        byte[] seed = SHA256.HashData([.. images.SelectMany(i => i)]);
        uint half = Half(-1);
        var taken = new HashSet<ushort>();
        for (int i = 0; i < sites.Count; i++)
        {
            Site site = sites[i];
            site.Key = Next(i);
            foreach (AsmSystem system in site.Versions.Keys)
            {
                Span<byte> entry = images[(int)system].AsSpan(4 * Entry * i, 4 * Entry);
                BitConverter.TryWriteBytes(entry[12..], site.Traits(system));
                BitConverter.TryWriteBytes(entry[16..], site.Spare);
                BitConverter.TryWriteBytes(entry[20..], site.Rooms.Last(system, site.Text, site.Bare));
                BitConverter.TryWriteBytes(entry[24..], site.Key);
            }
        }
        // Behind the last place: the function that does nothing, by whose call the package finds out where the runtime says that threads have to stop.
        // Its entry also says which system the image is for: a finished program may hold more than one of the images.
        ulong nothing = Next(sites.Count);
        foreach (AsmSystem system in AsmSpelling.Systems.Where(s => images[(int)s].Length > 0))
        {
            BitConverter.TryWriteBytes(images[(int)system].AsSpan(4 * (Entry * sites.Count + 4)), 1 + (int)system);
            BitConverter.TryWriteBytes(images[(int)system].AsSpan(4 * (Entry * sites.Count + 6)), nothing);
        }
        return nothing;

        ulong Next(int number)
        {
            uint upper = Half(number);
            for (int more = 1; !taken.Add((ushort)upper); more++) upper = Half(number + 1_000_000 * more);
            return (ulong)upper << 32 | half;
        }

        uint Half(int number)
        {
            for (int attempt = 0; ; attempt++)
            {
                uint found = BitConverter.ToUInt32(SHA256.HashData([.. seed, .. BitConverter.GetBytes(number), .. BitConverter.GetBytes(attempt)]));
                if ((found & 0xFFFF) is not (0 or 0xFFFF) && found >> 16 is not (0 or 0xFFFF)) return found;
            }
        }
    }

    /// <summary>The bytes of all texts for one system.</summary>
    /// <param name="sites">All places.</param>
    /// <param name="system">The system.</param>
    /// <param name="name">A word for the files' names; empty for the image that is used, whose assembler also says its warnings.</param>
    /// <param name="away">How many instructions of the smallest size stand in front of each text, which would otherwise begin at a multiple of 16.</param>
    /// <param name="origin">x64: the address that the assembler takes for the image's.</param>
    /// <returns>A table, then the code.</returns>
    /// <exception cref="Refused">An assembler refused a text.</exception>
    /// <exception cref="AsmException">A text names something that is not there, or an assembler could not run.</exception>
    private byte[] Assemble(IReadOnlyList<Site> sites, AsmSystem system, string name, int away, int origin)
    {
        bool arm64 = system == AsmSystem.Arm64;
        string source = Path.Combine(work, (system switch { AsmSystem.Windows => "x64-windows", AsmSystem.SystemV => "x64-unix", _ => "arm64" }) + (name.Length > 0 ? "-" + name : "") + (arm64 ? ".s" : ".asm")), image = Path.ChangeExtension(source, arm64 ? ".o" : ".bin");
        Listing listing = arm64 ? Arm64(sites, away) : X64(sites, system, away, origin);
        File.WriteAllText(source, listing.ToString());
        // All extensions, as NASM does it. Whether the CPU has one is a question at run time, and C# has the answers (Crc32.IsSupported).
        if (arm64) Run("llvm-mc", ["-triple=aarch64-unknown-linux-gnu", "-mattr=+all", "-filetype=obj", "-o", image, source], s_llvm, listing, name.Length == 0);
        else Run("nasm", ["-f", "bin", "-Xvc", "-o", image, source], s_nasm, listing, name.Length == 0);
        return arm64 ? Taken(sites, image) : File.ReadAllBytes(image);
    }

    /// <summary>The code of an object for ARM64, when nothing in it waits for a linker.</summary>
    /// <param name="sites">All places.</param><param name="path">The object.</param>
    /// <returns>A table, then the code.</returns>
    /// <exception cref="AsmException">A text names something that is not there, or has an address in it that only fits one place in memory.</exception>
    private static byte[] Taken(IReadOnlyList<Site> sites, string path)
    {
        (byte[] code, IReadOnlyList<(int At, string Name)> open) = ObjectFile.Read(path);
        foreach ((int at, string name) in open)
        {
            // The text that the place is in is the last one that begins in front of it.
            Site site = sites.Where(s => s.Versions.ContainsKey(AsmSystem.Arm64)).MaxBy(s => BitConverter.ToInt32(code, 4 * Entry * s.Index) is var start && start <= at ? start : -1)!;
            throw name.Length > 0 ? new AsmException($"{site.File}({site.Line}): error ASM0202: '{name}' is no register, no label of this text and no C# variable above it")
                : Fixed(site, "Take addresses with adr, and put distances into tables: .word case1 - table");
        }
        return code;
    }

    /// <summary>The x64 source for one system.</summary>
    /// <param name="sites">All places.</param><param name="system">Windows' calling convention or System V's.</param>
    /// <param name="away">How many bytes stand in front of each text.</param><param name="origin">The image's address.</param>
    /// <returns>NASM source.</returns>
    private static Listing X64(IReadOnlyList<Site> sites, AsmSystem system, int away, int origin)
    {
        Listing code = new Listing().Add($"bits 64\ndefault rel\norg {origin}\n{Frames.Back}image:\n");
        foreach (Site site in sites)
            code.Add(!site.Versions.ContainsKey(system) ? "times 8 dd 0\n" : $"dd asm${site.Index} - image, asm${site.Index}$in - image, asm${site.Index}$out - asm${site.Index}$in\ntimes 5 dd 0\n");
        code.Add("dd asm$nothing - image\ntimes 7 dd 0\nalign 16, int3\nasm$nothing:\nxor eax, eax\nret\n");
        foreach (Site site in sites.Where(s => s.Versions.ContainsKey(system))) Frames.X64(code.Add($"align 16, int3\ntimes {away} int3\n"), site, system);
        return code;
    }

    /// <summary>The ARM64 source.</summary>
    /// <param name="sites">All places.</param><param name="away">How many instructions stand in front of each text.</param>
    /// <returns>GNU source.</returns>
    private static Listing Arm64(IReadOnlyList<Site> sites, int away)
    {
        Listing code = new Listing().Add(".text\n.p2align 6\nimage:\n");
        foreach (Site site in sites)
            code.Add(!site.Versions.ContainsKey(AsmSystem.Arm64) ? ".zero 32\n" : $".word asm${site.Index} - image, asm${site.Index}$in - image, asm${site.Index}$out - asm${site.Index}$in\n.zero 20\n");
        code.Add(".word asm$nothing - image\n.zero 28\n.p2align 4\nasm$nothing:\nmov x0, #0\nret\n");
        foreach (Site site in sites.Where(s => s.Versions.ContainsKey(AsmSystem.Arm64))) Frames.Arm64(code.Add(".p2align 4\n" + string.Concat(Enumerable.Repeat("brk #0\n", away))), site);
        return code;
    }

    /// <summary>Makes sure that the system lets a program run: NuGet unpacks files on Linux and macOS without the right to that.</summary>
    /// <param name="path">The program.</param>
    /// <returns>The same program, or a copy of it in the build's own folder when somebody else owns the original.</returns>
    /// <exception cref="IOException">The copy could not be written.</exception>
    private string Runnable(string path)
    {
        const UnixFileMode Run = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        if (OperatingSystem.IsWindows() || (File.GetUnixFileMode(path) & Run) != 0) return path;
        try
        {
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | Run);
            return path;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            // A folder of packages that is only for reading, as in some containers. The two assemblers run several times at once, so the copy gets its name last.
            string own = Path.Combine(work, Path.GetFileName(path)), begun = own + "." + Guid.NewGuid().ToString("N");
            File.Copy(path, begun);
            File.SetUnixFileMode(begun, UnixFileMode.UserRead | UnixFileMode.UserWrite | Run);
            File.Move(begun, own, overwrite: true);
            return own;
        }
    }

    /// <summary>Runs an assembler and passes on what it says in MSBuild's own form.</summary>
    /// <param name="tool">Its name.</param><param name="arguments">Its command line.</param>
    /// <param name="message">What its messages look like.</param><param name="listing">The source, which knows where its lines come from.</param>
    /// <param name="speaks">Whether its warnings are wanted: the same source goes through it more than once.</param>
    /// <exception cref="Refused">It has refused some lines of a text.</exception>
    /// <exception cref="AsmException">It has refused something else, or it is not there.</exception>
    private void Run(string tool, IEnumerable<string> arguments, Regex message, Listing listing, bool speaks)
    {
        string path = Path.Combine(tools, tool + (OperatingSystem.IsWindows() ? ".exe" : ""));
        // The package's own folder has both of them or is not there at all, and then the targets have said so. So this is a folder that the project names.
        if (!File.Exists(path)) throw new AsmException($"AsmFoundation.Sdk.InlineAssembly : error ASM0293: There is no {Path.GetFileName(path)} in {tools}. The folder that AsmInlineToolsPath names has to hold nasm and llvm-mc");
        Process process;
        try { process = Process.Start(new ProcessStartInfo(Runnable(path), arguments) { RedirectStandardError = true, RedirectStandardOutput = true })!; }
        catch (System.ComponentModel.Win32Exception e) { throw new AsmException($"AsmFoundation.Sdk.InlineAssembly : error ASM0293: {tool} could not be started: {e.Message} ({path})"); }
        using (process)
        {
            // Both pipes at once: a tool that fills the unread one would never end.
            Task<string> standard = process.StandardOutput.ReadToEndAsync();
            string log = process.StandardError.ReadToEnd() + standard.Result;
            process.WaitForExit();
            Match[] said = [.. log.Split('\n').Select(l => message.Match(l.TrimEnd('\r'))).Where(m => m.Success)];
            foreach (Match m in said.Where(m => speaks && m.Groups["kind"].Value == "warning"))
            {
                (string place, string why, string line) = About(m);
                // The name is the code, as in AsmFoundation.Sdk's own builds, so that NoWarn can name it.
                string code = m.Groups["name"].Success ? m.Groups["name"].Value : "ASM0226";
                if (!_warned.TryAdd((place, why), true) || severities.Of(code) is not { } severity) continue;
                string all = $"{place}: {severity} {code}: {why}{line}";
                if (severity == "error") _grave.Enqueue(all);
                else Console.WriteLine(all);
            }
            if (process.ExitCode == 0) return;
            Match[] errors = [.. said.Where(m => m.Groups["kind"].Value != "warning")], causes = [.. errors.Where(m => !s_aftermath.IsMatch(m.Groups["text"].Value))];
            throw errors.Length > 0 ? new Refused([.. (causes.Length > 0 ? causes : errors).Select(About)]) : new AsmException($"AsmFoundation.Sdk.InlineAssembly : error ASM0298: {tool} has failed: {log.ReplaceLineEndings(" ")}");
        }

        // A message with its place in C#, and what stood there for the assembler: "mov cx, edx" says at once why "mov level, n" was wrong.
        (string Place, string Why, string Line) About(Match said)
        {
            string why = said.Groups["text"].Value.TrimEnd('.');
            return listing.Origin(int.Parse(said.Groups["line"].ValueSpan)) is not var (place, line, system) ? ("AsmFoundation.Sdk.InlineAssembly ", why, $" (from {tool}, about a line that the package has added)")
                : (place, why, $": {line} ({tool}{(system.Length > 0 ? $", in the translation for {system}" : "")})");
        }
    }
}
