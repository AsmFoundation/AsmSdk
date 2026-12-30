using System.Buffers.Binary;
using System.Diagnostics;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

/// <summary>
/// The small programs that open the documentation's Examples section. Eight of them are in this
/// file, and each of the others, the screensavers too, has one of its own (ExampleGalleryTests.Clear.cs and so on): Colors
/// (a SQLite extension), Postcard (a web server alone in its container), Gears (a web page that uses
/// SIMD, threads and the graphics chip), Live (code swapped while it runs), Guard (calling-convention
/// mistakes found by a test), Cycles (loops generated during the build), Fibers (new instructions
/// in a package) and Silk (assembly from one C# file). Each fact their pages state is checked here,
/// so a page cannot promise what the sample no longer does.
/// </summary>
/// <remarks>
/// <para>
/// What runs where: Colors and Guard have x64 and ARM64 sources and run on every build machine. Live,
/// Cycles and Silk are x64 assembly called from .NET, so they are skipped where .NET itself is ARM64
/// code. Rain and FiberStress are programs, whose x64 builds the ARM64 machines with an emulator run
/// too. Postcard is a Linux x64 program: Linux x64 or WSL. Gears is WebAssembly: its modules are
/// checked wherever Node is, and its page wherever Chrome, Chromium or Edge is.
/// </para>
/// <para>
/// Two of the checks are programs of their own under tests/projects: VecCheck plays SQLite for
/// Colors' extension, with every vector at the edge of a page nobody may read, and OrbitCheck
/// follows Silk's engine in plain C#, bit for bit.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
[Collection(InPlaceCollection.Name)]
public sealed partial class ExampleGalleryTests(SdkUnderTest sdk)
{
    /// <summary>Where the runs keep their files: under the repository, so WSL sees them at the same relative path.</summary>
    private static readonly string RunFolder = Path.Combine(Repo.Artifacts, "test-run");

    /// <summary>Fails the calling test at once, with the build log, when the samples did not build.</summary>
    private void RequireSamples() =>
        Assert.True(sdk.SamplesBuild.ExitCode == 0, "the samples did not build: " + sdk.SamplesBuild.Tail());

    /// <summary>Skips the calling test where .NET cannot load x64 assembly.</summary>
    /// <param name="sample">The sample, for the reason.</param>
    /// <param name="avx2">Whether it needs AVX2 and FMA besides.</param>
    private static void NeedX64Dotnet(string sample, bool avx2 = false)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            Assert.Skip($"{sample} is x64 assembly called from .NET, and .NET is {RuntimeInformation.ProcessArchitecture} here");
        }

        if (avx2 && !(Avx2.IsSupported && Fma.IsSupported))
        {
            Assert.Skip($"{sample} needs a processor with AVX2 and FMA");
        }
    }

    /// <summary>Runs a sample's framework-dependent .NET program from its Release output.</summary>
    /// <param name="assembly">The program's .dll, as a path under samples/.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <returns>The run's result.</returns>
    private static CommandResult RunSample(string[] assembly, params string[] arguments) =>
        Command.Run("dotnet", [Repo.Sample(assembly), .. arguments], Repo.Root);

    /// <summary>
    /// Copies a sample to a folder of the calling test's own, with the files that make samples/ a
    /// repository, so that a test can change its sources without touching the checkout.
    /// </summary>
    /// <param name="name">The sample's folder under samples/.</param>
    /// <param name="purpose">What tells this copy from others: a folder name under artifacts/test-run.</param>
    /// <returns>The copy of the sample's folder.</returns>
    /// <remarks>nuget.config names the local feed by a relative path, which the copy gets as an absolute one.</remarks>
    private static string CopySample(string name, string purpose)
    {
        string root = Path.Combine(RunFolder, purpose);
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        string source = Repo.Sample(name), target = Path.Combine(root, name);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            if (relative.Split('/', '\\').Any(part => part is "bin" or "obj")) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(target, relative))!);
            File.Copy(file, Path.Combine(target, relative));
        }

        File.Copy(Repo.Sample("global.json"), Path.Combine(root, "global.json"));
        File.Copy(Repo.Sample("Directory.Build.props"), Path.Combine(root, "Directory.Build.props"));
        File.WriteAllText(Path.Combine(root, "nuget.config"),
            File.ReadAllText(Repo.Sample("nuget.config")).Replace("../artifacts/packages", Path.Combine(Repo.Artifacts, "packages")));
        return target;
    }

    /// <summary>
    /// Runs one platform's x64 build of a program where this machine can: natively, under the x64
    /// emulation of Windows on Arm and Apple silicon, or in WSL. Skips the calling test elsewhere.
    /// </summary>
    /// <param name="rid">win-x64, linux-x64 or osx-x64.</param>
    /// <param name="folder">The project's output folder for all platforms (bin/Release/libc).</param>
    /// <param name="name">The program's name without an extension.</param>
    /// <param name="arguments">Its arguments, plain words.</param>
    /// <returns>The run's result.</returns>
    private static CommandResult RunX64(string rid, string folder, string name, params string[] arguments)
    {
        string program = Path.Combine(folder, rid, ProgramTests.ProgramFile(rid, name));
        if (rid == "linux-x64")
        {
            string relative = Repo.Relative(program);
            return LinuxRunner.RunShell($"chmod +x '{relative}' && './{relative}' {string.Join(' ', arguments)}");
        }

        if (rid != (OperatingSystem.IsWindows() ? "win-x64" : OperatingSystem.IsMacOS() ? "osx-x64" : ""))
        {
            Assert.Skip($"{Repo.HostRid} does not run {rid} programs");
        }

        if (OperatingSystem.IsWindows()) return Command.Run(program, arguments, Repo.Root);
        File.SetUnixFileMode(program, File.GetUnixFileMode(program) | UnixFileMode.UserExecute);
        CommandResult run = Command.Run("arch", ["-x86_64", program, .. arguments], Repo.Root);
        if (run.Output.Contains("Bad CPU type", StringComparison.Ordinal)) Assert.Skip("Rosetta 2 is not installed on this Mac");
        return run;
    }

    /// <summary>A port on this machine that nothing listens on.</summary>
    /// <returns>Its number. Somebody else could take it before the caller does, which has not happened yet.</returns>
    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    // ---- Colors ----

    /// <summary>
    /// SQL that calls assembly: the sample loads the extension into the SQLite of
    /// Microsoft.Data.Sqlite and orders 916 names by vec_distance, on this machine's platform.
    /// </summary>
    [Fact]
    public void Colors_orders_names_by_a_distance_computed_in_assembly()
    {
        RequireSamples();
        CommandResult run = RunSample(["Colors", "App", "bin", "Release", "net10.0", "colors.dll"], "#8c5a3c", "#3eea8c");
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Equal(["#8c5a3c is cocoa, then sepia, dirt brown, dark taupe", "#3eea8c is weird green, then turquoise green, aqua green, lightish green"],
            run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')));
        CommandResult wrong = RunSample(["Colors", "App", "bin", "Release", "net10.0", "colors.dll"], "brown");
        Assert.Equal(2, wrong.ExitCode);
        Assert.Contains("colors: brown is not a color like #8c5a3c", wrong.StdErr);
    }

    /// <summary>
    /// The extension's arithmetic against 64-bit C# for every length up to 300 floats, its answers to
    /// NULL and to unequal lengths, and that it reads no byte past a vector (VecCheck).
    /// </summary>
    [Fact]
    public void Colors_extension_agrees_with_csharp_and_stays_inside_its_vectors()
    {
        CommandResult build = sdk.Once("build VecCheck", () => sdk.Dotnet("build", "tests/projects/VecCheck/VecCheck.csproj", "-c", "Release"));
        Assert.True(build.ExitCode == 0, build.Tail());
        CommandResult run = Command.Run("dotnet", [Repo.TestProjectPath("VecCheck", "bin", "Release", "net10.0", "VecCheck.dll")], Repo.Root);
        Assert.True(run.ExitCode == 0, $"exit {run.ExitCode}: {run.Tail()}");
        Assert.StartsWith("300 lengths right to ", run.StdOut);
    }

    /// <summary>The library's one export is the name SQLite derives from its file's, on every OS, and it needs no other library.</summary>
    /// <param name="rid">The platform.</param>
    /// <param name="file">Its library.</param>
    [Theory]
    [InlineData("win-x64", "vec.dll")]
    [InlineData("win-arm64", "vec.dll")]
    [InlineData("linux-x64", "libvec.so")]
    [InlineData("linux-arm64", "libvec.so")]
    [InlineData("osx-x64", "libvec.dylib")]
    [InlineData("osx-arm64", "libvec.dylib")]
    public void Colors_extension_exports_what_sqlite_looks_for(string rid, string file)
    {
        RequireSamples();
        string path = Repo.Sample("Colors", "Vec", "bin", "Release", "freestanding", rid, file);
        string dump = sdk.ReadObj(path, "--coff-exports", "--dyn-syms", "--symbols", "--needed-libs");
        Assert.Contains("sqlite3_vec_init", dump);
        if (rid.StartsWith("win-", StringComparison.Ordinal))
        {
            Assert.Equal("sqlite3_vec_init", Assert.Single(Regex.Matches(sdk.ReadObj(path, "--coff-exports"), @"Name: (\S+)")).Groups[1].Value);
        }
        else if (rid.StartsWith("linux-", StringComparison.Ordinal))
        {
            string symbols = sdk.ReadElf(path, "--dyn-syms");
            Assert.Equal("sqlite3_vec_init", Assert.Single(Regex.Matches(symbols, @"(?:FUNC|OBJECT|NOTYPE)\s+GLOBAL\s+\S+\s+\d+\s+(\S+)")).Groups[1].Value);
            Assert.DoesNotContain("(NEEDED)", sdk.ReadElf(path, "-d"));
        }
    }

    // ---- Postcard ----

    /// <summary>Postcard's program, for linux-x64.</summary>
    private static readonly string Postcard = Repo.Sample("Postcard", "bin", "Release", "freestanding", "linux-x64", "postcard");

    /// <summary>The program that is a whole website: static, below 6 KB, with no interpreter and no library to load.</summary>
    [Fact]
    public void Postcard_is_one_static_file_of_five_kilobytes()
    {
        RequireSamples();
        string text = sdk.ReadElf(Postcard, "-h", "-l", "-d");
        Assert.Contains("EXEC (Executable file)", text);
        Assert.DoesNotContain("INTERP", text);
        Assert.DoesNotContain("(NEEDED)", text);
        long size = new FileInfo(Postcard).Length;
        Assert.True(size < 6000, $"postcard is {size} bytes");
    }

    /// <summary>
    /// What a browser and less polite visitors get: every file of www/ as it is, HEAD, 404 and 405,
    /// sixty requests in one packet answered in order, a request that arrives byte by byte, and an
    /// orderly end on SIGTERM, which is what stops a container at once.
    /// </summary>
    [Fact]
    public void Postcard_serves_its_pages()
    {
        RequireSamples();
        using var server = new PostcardServer();
        string www = Repo.Sample("Postcard", "www");
        var pages = new Dictionary<string, (string Type, byte[] Body)>
        {
            ["/"] = ("text/html; charset=utf-8", File.ReadAllBytes(Path.Combine(www, "index.html"))),
            ["/style.css"] = ("text/css; charset=utf-8", File.ReadAllBytes(Path.Combine(www, "style.css"))),
            ["/dusk.svg"] = ("image/svg+xml", File.ReadAllBytes(Path.Combine(www, "dusk.svg"))),
            ["/stamp.svg"] = ("image/svg+xml", File.ReadAllBytes(Path.Combine(www, "stamp.svg"))),
        };
        Assert.Equal(Directory.GetFiles(www).Length, pages.Count + 1);      // and 404.html
        byte[] missing = File.ReadAllBytes(Path.Combine(www, "404.html"));

        using (var visitor = new Visitor(server.Port))
        {
            foreach ((string path, (string type, byte[] body)) in pages)
            {
                visitor.Say($"GET {path} HTTP/1.1\r\nHost: x\r\n\r\n");
                (string status, string contentType, byte[] got) = visitor.Answer();
                Assert.Equal("HTTP/1.1 200 OK", status);
                Assert.Equal(type, contentType);
                Assert.Equal(body, got);
            }

            visitor.Say("GET /?from=a-link HTTP/1.1\r\n\r\n");
            Assert.Equal(pages["/"].Body, visitor.Answer().Body);
            visitor.Say("GET /style.cs HTTP/1.1\r\n\r\n");
            (string notFound, _, byte[] page) = visitor.Answer();
            Assert.Equal("HTTP/1.1 404 Not Found", notFound);
            Assert.Equal(missing, page);
            // HEAD's answer has a length and no body: the next answer has to follow it directly.
            visitor.Say("HEAD / HTTP/1.1\r\n\r\nGET /style.css HTTP/1.1\r\n\r\n");
            Assert.Equal("HTTP/1.1 200 OK", visitor.Answer(headOnly: true).Status);
            Assert.Equal(pages["/style.css"].Body, visitor.Answer().Body);

            string[] order = [.. Enumerable.Range(0, 15).SelectMany(_ => new[] { "/", "/dusk.svg", "/none", "/style.css" })];
            visitor.Say(string.Concat(order.Select(path => $"GET {path} HTTP/1.1\r\n\r\n")));
            foreach (string path in order) Assert.Equal(pages.TryGetValue(path, out var known) ? known.Body : missing, visitor.Answer().Body);

            foreach (char letter in "GET /stamp.svg HTTP/1.1\r\nHost: slow\r\n\r\n") visitor.Say(letter.ToString());
            Assert.Equal(pages["/stamp.svg"].Body, visitor.Answer().Body);
        }

        using (var visitor = new Visitor(server.Port))
        {
            visitor.Say("POST / HTTP/1.1\r\nContent-Length: 3\r\n\r\nabc");
            Assert.Equal("HTTP/1.1 405 Method Not Allowed", visitor.Answer().Status);
            Assert.True(visitor.IsClosed(), "the connection stays open after a request with a body, which nobody has read");
        }

        Assert.Equal(0, server.Stop());
    }

    /// <summary>
    /// The program is where the Dockerfile looks for it after the page's publish command, and nothing else
    /// is. Finding that out takes no Docker, so every build machine does, not only the one that builds
    /// the image.
    /// </summary>
    [Fact]
    public void Postcard_publishes_what_its_Dockerfile_copies()
    {
        string folder = PublishPostcard("postcard-publish");
        string source = Regex.Match(File.ReadAllText(Path.Combine(folder, "Dockerfile")), @"^COPY (\S+) /postcard$", RegexOptions.Multiline).Groups[1].Value;
        Assert.Equal([source], Directory.EnumerateFiles(Path.Combine(folder, "out"), "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/')));
    }

    /// <summary>Publishes a copy of Postcard with the very command its page gives, so that the page cannot give a wrong one.</summary>
    /// <param name="purpose">The copy's folder name under artifacts/test-run.</param>
    /// <returns>The copy of the sample's folder, with what the command published in it.</returns>
    private string PublishPostcard(string purpose)
    {
        RequireSamples();
        string folder = CopySample("Postcard", purpose);
        string page = File.ReadAllText(Path.Combine(Repo.Root, "docs", "examples", "postcard.md"));
        string command = Regex.Match(page, "^dotnet (publish .+)$", RegexOptions.Multiline).Groups[1].Value;
        Assert.StartsWith("publish ", command);
        CommandResult publish = sdk.DotnetIn(folder, command.Split(' '));
        Assert.True(publish.ExitCode == 0, publish.Tail());
        return folder;
    }

    /// <summary>
    /// The container the page shows: made with its publish command and the sample's own Dockerfile, FROM
    /// scratch, it holds the program and nothing else, serves the page as user 65534 and stops at once.
    /// </summary>
    [Fact]
    public void Postcard_is_alone_in_its_container()
    {
        RequireSamples();
        if (RuntimeInformation.OSArchitecture != Architecture.X64 || !LinuxRunner.DockerRunsLinuxContainers())
        {
            Assert.Skip("No Docker with Linux x64 containers here");
        }

        string folder = PublishPostcard("postcard-image");
        const string Image = "asmsdk-test-postcard";
        CommandResult build = Command.Run("docker", ["build", "-t", Image, "."], folder);
        Assert.True(build.ExitCode == 0, build.Tail());
        string id = Command.Run("docker", ["run", "-d", "--rm", "-p", "127.0.0.1::8080", Image]).StdOut.Trim();
        try
        {
            string port = Command.Run("docker", ["port", id, "8080"]).StdOut.Trim().Split(':')[^1];
            using (var visitor = new Visitor(int.Parse(port, CultureInfo.InvariantCulture)))
            {
                visitor.Say("GET / HTTP/1.1\r\n\r\n");
                Assert.Equal(File.ReadAllBytes(Path.Combine(folder, "www", "index.html")), visitor.Answer().Body);
            }

            // Docker puts empty files of its own into every container (etc/hosts and the like). The image
            // brought the only one that holds something.
            string export = Path.Combine(folder, "container.tar");
            Assert.Equal(0, Command.Run("docker", ["export", "-o", export, id]).ExitCode);
            var files = new List<(string Name, long Length)>();
            using (var tar = new TarReader(File.OpenRead(export)))
            {
                while (tar.GetNextEntry() is { } entry)
                {
                    if (entry.Length > 0) files.Add((entry.Name, entry.Length));
                }
            }

            Assert.Equal([("postcard", new FileInfo(Path.Combine(folder, "out", "postcard")).Length)], files);
            var watch = Stopwatch.StartNew();
            Assert.Equal(0, Command.Run("docker", ["stop", id]).ExitCode);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"docker stop took {watch.Elapsed}: SIGTERM was not heard, and it waited to kill");
        }
        finally
        {
            Command.Run("docker", ["rm", "-f", id]);
            Command.Run("docker", ["image", "rm", "-f", Image]);
        }
    }

    // ---- Gears ----

    /// <summary>One of the two modules of Gears, as the samples' build left it.</summary>
    /// <param name="project">Gravity, or Relaxed for the one with relaxed SIMD.</param>
    /// <param name="name">The module's file name, which is also what the page asks the server for.</param>
    /// <returns>Its path.</returns>
    private static string GearsModule(string project, string name) =>
        Repo.Sample("Gears", project, "bin", "Release", "freestanding", "browser-wasm", name);

    /// <summary>
    /// Both modules under Node (samples/Gears/check.mjs): the three ways of computing the pulls against
    /// double precision, four threads against one bit for bit in 500 jobs, helpers that are woken for nothing,
    /// a step in time, and the picture.
    /// </summary>
    [Fact]
    public void Gears_modules_pass_their_checks()
    {
        RequireSamples();
        if (!Command.OnPath("node")) Assert.Skip("No Node on PATH to run the modules of Gears here");
        CommandResult run = Command.Run("node", [Repo.Sample("Gears", "check.mjs")], Repo.Root);
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("all passed", run.StdOut);
        // Eight lines for each module: a check that no longer runs would be missed without a word.
        Assert.Equal([8, 8], new[] { "gravity", "gravity.relaxed" }.Select(module => Regex.Count(run.StdOut, $"^ok     {Regex.Escape(module)}: ", RegexOptions.Multiline)));
    }

    /// <summary>
    /// What the page's threads depend on comes with every file: the two headers, a type that the browser
    /// accepts for a script or a module, and the order to ask each time, without which a browser goes on
    /// using the module of an earlier build. The modules are this build's, byte for byte.
    /// </summary>
    /// <returns>A task that ends with the last answer.</returns>
    [Fact]
    public async Task Gears_server_sends_the_modules_and_the_headers_for_threads()
    {
        RequireSamples();
        CancellationToken cancel = TestContext.Current.CancellationToken;
        string wwwroot = Repo.Sample("Gears", "Web", "wwwroot");
        var files = new Dictionary<string, (string Type, string File)>
        {
            ["/"] = ("text/html", Path.Combine(wwwroot, "index.html")),
            ["/index.html"] = ("text/html", Path.Combine(wwwroot, "index.html")),
            ["/gears.mjs"] = ("text/javascript", Path.Combine(wwwroot, "gears.mjs")),
            ["/helper.mjs"] = ("text/javascript", Path.Combine(wwwroot, "helper.mjs")),
            ["/gpu.mjs"] = ("text/javascript", Path.Combine(wwwroot, "gpu.mjs")),
            ["/gravity.wasm"] = ("application/wasm", GearsModule("Gravity", "gravity.wasm")),
            ["/gravity.relaxed.wasm"] = ("application/wasm", GearsModule("Relaxed", "gravity.relaxed.wasm")),
        };
        Assert.Equal(Directory.GetFiles(wwwroot).Length, files.Count - 3);      // "/" and the modules are not in it
        using var server = new SampleServer("Gears", "Web", "bin", "Release", "net10.0", "gears.dll");
        using var client = new HttpClient { BaseAddress = server.Address };
        foreach ((string path, (string type, string file)) in files)
        {
            using HttpResponseMessage answer = await client.GetAsync(path, cancel);
            Assert.True(answer.StatusCode == HttpStatusCode.OK, $"{path}: {answer.StatusCode}");
            Assert.Equal(type, answer.Content.Headers.ContentType?.MediaType);
            Assert.Equal(File.ReadAllBytes(file), await answer.Content.ReadAsByteArrayAsync(cancel));
            Assert.Equal("same-origin", Assert.Single(answer.Headers.GetValues("Cross-Origin-Opener-Policy")));
            Assert.Equal("require-corp", Assert.Single(answer.Headers.GetValues("Cross-Origin-Embedder-Policy")));
            Assert.Equal("no-cache", answer.Headers.CacheControl?.ToString());
        }

        using HttpResponseMessage missing = await client.GetAsync("/none.wasm", cancel);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    /// <summary>
    /// Goes through the gears of the page as a visitor does and tells what each came to. The page shifts up by
    /// itself until somebody clicks. A gear has been compared with second gear once its button carries data-off,
    /// and a gear that the browser does not have is closed and says why (off is -1 then).
    /// </summary>
    private const string EveryGear = """
        (async () => {
          const buttons = [...document.querySelectorAll("#gears button")], count = document.getElementById("count");
          const until = async (what, done) => {
            for (const end = Date.now() + 60_000; !done(); await new Promise((again) => setTimeout(again, 20))) {
              if (Date.now() > end) throw new Error(`${what} took more than a minute. The page says: ${document.getElementById("say").textContent}`);
            }
          };
          await until("Loading", () => buttons.some((button) => !button.disabled));
          count.value = "4096";
          count.dispatchEvent(new Event("change"));
          const gears = [];
          for (const button of buttons) {
            const says = button.querySelector("small").textContent;
            if (button.disabled) { gears.push({ says, off: -1 }); continue; }
            button.click();
            await until(says, () => button.dataset.off !== undefined);
            gears.push({ says, off: Number(button.dataset.off) });
          }
          return { isolated: crossOriginIsolated, gears };
        })()
        """;

    /// <summary>
    /// The page itself, in a browser without a window: each of its four gears computes the pulls that
    /// second gear computes, third gear with four threads in one memory, and fourth gear with the shader,
    /// on a graphics chip that the browser imitates in software, because a build machine has none.
    /// </summary>
    /// <returns>A task that ends when the last gear has been compared.</returns>
    /// <remarks>
    /// Second and third gear run the same instructions on the same numbers, so they agree to the last bit.
    /// The other two add in another order: over 400 random galaxies, first gear was never further off than
    /// 0.00014 of a typical pull. A wrong formula is off by about the whole of it.
    /// </remarks>
    [Fact]
    public async Task Gears_page_computes_the_same_in_every_gear()
    {
        RequireSamples();
        string? program = Browser.Find();
        if (program is null) Assert.Skip("No Chrome, Chromium or Edge to open the page of Gears with here");

        using var server = new SampleServer("Gears", "Web", "bin", "Release", "net10.0", "gears.dll");
        using var browser = new Browser(program, new Uri(server.Address, "?threads=4"), "gears");
        JsonElement page = await browser.Evaluate(EveryGear, TestContext.Current.CancellationToken);

        Assert.True(page.GetProperty("isolated").GetBoolean(), "the two headers did not isolate the page");
        (string Says, double Off)[] gears = [.. page.GetProperty("gears").EnumerateArray().Select(gear => (gear.GetProperty("says").GetString()!, gear.GetProperty("off").GetDouble()))];
        Assert.Equal(["one core", "one core, relaxed SIMD", "4 threads with SIMD"], gears[..3].Select(gear => gear.Says));
        Assert.InRange(gears[0].Off, 0, 0.001);
        Assert.Equal(0, gears[1].Off);
        Assert.Equal(0, gears[2].Off);
        if (gears[3].Off < 0) Assert.Skip($"The page's first three gears agree. Its fourth was not tried, because the page says: {gears[3].Says}");
        Assert.InRange(gears[3].Off, 0, 0.001);
    }

    /// <summary>
    /// The guide (samples/Gears/README.md, which the documentation site shows as a page) quotes the
    /// example's files word for word, and its links lead somewhere: to files of this repository, and to
    /// pages and headings of the site. They are whole addresses, because GitHub and the site show the same
    /// text from two places, and DocFX checks no such address.
    /// </summary>
    [Fact]
    public void Gears_guide_quotes_its_files_and_links_to_what_exists()
    {
        string guide = Read(Repo.Sample("Gears", "README.md"));
        string[] files = [.. new[] { "Gravity/gravity.wasm.s", "Gravity/Gravity.asmproj", "Relaxed/Relaxed.asmproj", "Web/Program.cs", "Web/wwwroot/gears.mjs", "Web/wwwroot/helper.mjs", "Web/wwwroot/gpu.mjs" }
            .Select(file => Read(Repo.Sample("Gears", file)))];
        string[] quotes = [.. Regex.Matches(guide, @"^```(?!sh\n)\w+\n(.*?)^```$", RegexOptions.Singleline | RegexOptions.Multiline).Select(quote => quote.Groups[1].Value)];
        Assert.True(quotes.Length >= 10, $"only {quotes.Length} pieces of code found in the guide");
        Assert.All(quotes, quote => Assert.True(files.Any(file => file.Contains(quote, StringComparison.Ordinal)), $"in no file of the example:\n{quote}"));

        LinksLeadSomewhere(guide);

        // A checkout on Windows may have other line ends than the text above.
        static string Read(string file) => File.ReadAllText(file).ReplaceLineEndings("\n");
    }

    /// <summary>
    /// Fails when a sample's README links to a file of this repository, or to a page or heading of the site, that is not there.
    /// </summary>
    /// <param name="guide">The README's text. Its links are whole addresses, because GitHub shows it too.</param>
    private static void LinksLeadSomewhere(string guide)
    {
        string[] linked = [.. Regex.Matches(guide, @"https://github\.com/AsmFoundation/AsmSdk/blob/main/([^)\s]+)").Select(link => link.Groups[1].Value)];
        Assert.NotEmpty(linked);
        Assert.All(linked, file => Assert.True(File.Exists(Path.Combine(Repo.Root, file)), $"the guide links to {file}, which is not there"));

        Match[] pages = Regex.Matches(guide, @"https://asmfoundation\.github\.io/AsmSdk/([^)\s#]+)(?:#([^)\s]+))?").ToArray();
        Assert.NotEmpty(pages);
        Assert.All(pages, link =>
        {
            string page = Path.Combine(Repo.Root, "docs", Regex.Replace(link.Groups[1].Value, @"\.html$", ".md"));
            Assert.True(File.Exists(page), $"the guide links to {link.Value}, which is not there");
            if (link.Groups[2].Success)
            {
                // DocFX makes a heading's anchor from its letters, digits and hyphens, in lower case.
                Assert.Contains(link.Groups[2].Value, File.ReadLines(page).Where(line => line.StartsWith('#'))
                    .Select(line => Regex.Replace(line.TrimStart('#').Trim().ToLowerInvariant(), "[^a-z0-9 -]", "").Replace(' ', '-')));
            }
        });
    }

    // ---- Live ----

    /// <summary>
    /// The scene changes while the program runs: saved lines are on the screen in the next version, a
    /// line that does not assemble is reported with its place while the old picture goes on, and
    /// the scene's own clock never starts again. The lines are the ones that the example's page tells
    /// its reader to paste, read from the page itself.
    /// </summary>
    [Fact]
    public void Live_swaps_the_code_while_it_runs()
    {
        NeedX64Dotnet("Live");
        string folder = CopySample("Live", "live"), source = Path.Combine(folder, "Scene", "scene.asm"), shots = Path.Combine(RunFolder, "live", "shots");
        string temporary = Directory.CreateDirectory(Path.Combine(RunFolder, "live", "tmp")).FullName;
        CommandResult build = sdk.DotnetIn(folder, ["build", "Host", "-c", "Release"]);
        Assert.True(build.ExitCode == 0, build.Tail());
        string original = File.ReadAllText(source);
        // The page shows the line between the scene's two rulers, then two others for its place.
        string[] blocks = [.. Regex.Matches(File.ReadAllText(Path.Combine(Repo.Root, "docs", "examples", "live.md")), "```nasm\n(.*?)```", RegexOptions.Singleline).Select(block => block.Groups[1].Value)];
        Assert.Equal(3, blocks.Length);
        string line = blocks[0].Split('\n')[1] + "\n", rings = blocks[1], skin = blocks[2];
        Assert.Contains(blocks[0], original);

        // The host builds the scene itself and unloads each version; it ends when this test kills it,
        // so its copies go to a folder that the next run deletes.
        var environment = new Dictionary<string, string?>(sdk.TestEnvironment) { ["TMP"] = temporary, ["TEMP"] = temporary, ["TMPDIR"] = temporary, ["MSBUILDDISABLENODEREUSE"] = "1" };
        using var host = new Conversation("dotnet", [Path.Combine(folder, "Host", "bin", "Release", "net10.0", "live.dll"), "--frames", shots, "1000000"], environment);
        host.WaitFor("building scene.asm");
        WaitForPicture(5);
        File.WriteAllText(source, original.Replace(line, rings));
        Match second = host.WaitFor(@"^frame (\d+): version 2, \d+ ms after the save, at ([\d.,]+) s$");
        int frame = int.Parse(second.Groups[1].Value, CultureInfo.InvariantCulture);
        WaitForPicture(frame + 1);

        // Two pictures of the old code differ a little, the balls having moved; the new code's differ everywhere.
        Assert.True(Difference(frame - 1, frame) > 5 * Difference(frame - 2, frame - 1), "version 2 looks like version 1");
        // 25 pictures are a second of the scene's time, the first version's included: nothing began again.
        Assert.Equal(frame * 0.04, double.Parse(second.Groups[2].Value, CultureInfo.CurrentCulture), 1);

        File.WriteAllText(source, original.Replace(line, "    mulp    xmm0, xmm0\n"));
        Match typo = host.WaitFor(@"^frame (\d+): scene\.asm\((\d+)\): error : instruction expected, found `mulp xmm0'");
        Assert.Equal("    mulp    xmm0, xmm0", File.ReadAllLines(source)[int.Parse(typo.Groups[2].Value, CultureInfo.InvariantCulture) - 1]);
        WaitForPicture(int.Parse(typo.Groups[1].Value, CultureInfo.InvariantCulture) + 5);      // and it goes on drawing
        File.WriteAllText(source, original.Replace(line, skin));
        frame = int.Parse(host.WaitFor(@"^frame (\d+): version 3, ").Groups[1].Value, CultureInfo.InvariantCulture);
        WaitForPicture(frame + 1);
        Assert.True(Difference(frame - 1, frame) > 5 * Difference(frame, frame + 1), "version 3 looks like version 2");

        // Waits until the host has finished a picture; the one after it may still be growing.
        void WaitForPicture(int number)
        {
            string next = Path.Combine(shots, $"{number + 1:0000}.ppm");
            for (var waited = Stopwatch.StartNew(); !File.Exists(next); Thread.Sleep(10))
            {
                Assert.True(waited.Elapsed < TimeSpan.FromMinutes(3) && !host.HasExited, $"no picture {number}: {host.Said}");
            }
        }

        // The mean difference of two pictures' bytes.
        double Difference(int one, int other)
        {
            byte[] a = File.ReadAllBytes(Path.Combine(shots, $"{one:0000}.ppm")), b = File.ReadAllBytes(Path.Combine(shots, $"{other:0000}.ppm"));
            return a.Zip(b, (x, y) => (double)Math.Abs(x - y)).Average();
        }
    }

    // ---- Guard ----

    /// <summary>
    /// The guard's own tests pass on this machine (Guard.Tests: every suspect counts right, and
    /// exactly its planted mistake is named), and its report counts them for this platform:
    /// the same functions, with two mistakes that only Windows punishes, one that only the others do,
    /// and one that Apple silicon allows.
    /// </summary>
    [Fact]
    public void Guard_names_every_planted_mistake_on_this_platform()
    {
        RequireSamples();
        CommandResult tests = RunSample(["Guard", "Guard.Tests", "bin", "Release", "net10.0", "Guard.Tests.dll"]);
        Assert.True(tests.ExitCode == 0 && tests.StdOut.Contains("Failed: 0", StringComparison.Ordinal), $"exit {tests.ExitCode}: {tests.Tail()}");
        CommandResult report = RunSample(["Guard", "Check", "bin", "Release", "net10.0", "check.dll"]);
        Assert.True(report.ExitCode == 0, report.Output);
        Assert.DoesNotContain("WRONG", report.StdOut);
        bool arm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
        int caught = arm ? OperatingSystem.IsMacOS() ? 5 : 6 : OperatingSystem.IsWindows() ? 9 : 8;
        Assert.Matches(new Regex($"^{(arm ? 7 : 11)} functions with the right answer, {caught} with a mistake on ", RegexOptions.Multiline), report.StdOut);
    }

    // ---- Cycles ----

    /// <summary>
    /// The table has a line for every instruction of instructions.txt, in its order, and the
    /// adds that serve as the clock take the one cycle they stand for. "-" is allowed: it is what the
    /// program prints when a machine is too busy to measure on.
    /// </summary>
    [Fact]
    public void Cycles_prints_a_cost_for_every_line_of_its_list()
    {
        RequireSamples();
        NeedX64Dotnet("Cycles", avx2: true);
        string[] names = [.. File.ReadLines(Repo.Sample("Cycles", "Probes", "instructions.txt"))
            .Where(line => line.Trim().Length != 0 && !line.StartsWith('#')).Select(line => line.Split('|')[0].Trim())];
        CommandResult run = RunSample(["Cycles", "App", "bin", "Release", "net10.0", "cycles.dll"]);
        Assert.True(run.ExitCode == 0, run.Output);
        Match[] rows = Regex.Matches(run.StdOut, @"^(?<name>.{24})\s*(?<chained>-|[\d.,]+)\s+(?<alone>-|[\d.,]+)\r?$", RegexOptions.Multiline).ToArray();
        Assert.Equal(names, rows.Select(row => row.Groups["name"].Value.TrimEnd()));
        if (double.TryParse(rows[0].Groups["chained"].Value, out double clock)) Assert.InRange(clock, 0.95, 1.05);
    }

    /// <summary>
    /// The generator of the page: it runs once although four platforms are built side by side, not at
    /// all when its inputs have not changed, and a bad line in its list stops the build with the
    /// line's place.
    /// </summary>
    [Fact]
    public void Cycles_writes_its_loops_once_and_only_when_they_change()
    {
        RequireSamples();
        var ran = new Regex(@"generate\.cs: \d+ instructions became [\d.,]+ bytes of assembly");
        Assert.Single(ran.Matches(sdk.SamplesBuild.StdOut));

        string folder = CopySample("Cycles", "cycles");
        Assert.Single(ran.Matches(Build(0)));
        Assert.Empty(ran.Matches(Build(0)));
        string list = Path.Combine(folder, "Probes", "instructions.txt");
        File.AppendAllText(list, "inc r64 | inc rax | inc {r}\n");
        Assert.Single(ran.Matches(Build(0)));
        int lines = File.ReadAllLines(list).Length;
        File.AppendAllText(list, "this line is wrong\n");
        Assert.Contains($"instructions.txt({lines + 1}): error PROBE001: a line is name | chained | on its own", Build(1));

        string Build(int exit)
        {
            CommandResult build = sdk.DotnetIn(folder, ["build", "Probes", "-c", "Release", "-v:n"]);
            Assert.True(build.ExitCode == exit, build.Tail());
            return build.StdOut;
        }
    }

    // ---- Fibers, and Rain, which uses them ----

    /// <summary>Packs samples/Fibers into the local feed, once.</summary>
    /// <returns>The pack's result.</returns>
    private CommandResult PackFibers() => sdk.Once("pack Fibers", () => sdk.Dotnet("pack", "samples/Fibers/Fibers.asmproj", "-c", "Release"));

    /// <summary>The package is an include file and a static library for each platform; pack needed no list of them.</summary>
    [Fact]
    public void Fibers_package_holds_the_macros_and_a_library_per_platform()
    {
        CommandResult pack = PackFibers();
        Assert.True(pack.ExitCode == 0, pack.Tail());
        Assert.Equal(
            new SortedSet<string>(StringComparer.Ordinal)
            {
                "Samples.Fibers.nuspec", "include/fibers.inc", "lib/netstandard1.0/_._",
                "build/netstandard1.0/Samples.Fibers.props", "buildTransitive/netstandard1.0/Samples.Fibers.props",
                "native/win-x64/freestanding/fibers.lib", "native/linux-x64/freestanding/libfibers.a",
                "native/linux-musl-x64/freestanding/libfibers.a", "native/osx-x64/freestanding/libfibers.a",
            },
            SdkUnderTest.PackageEntries(Path.Combine(Repo.Artifacts, "packages", "Samples.Fibers.1.0.0.nupkg")));
    }

    /// <summary>
    /// Rain, built against the package by version, draws the same 300th picture on every system: 161
    /// fibers, their random numbers and their turns come out equal, down to the last byte.
    /// </summary>
    /// <param name="rid">The platform whose build runs.</param>
    [Theory]
    [InlineData("win-x64")]
    [InlineData("linux-x64")]
    [InlineData("osx-x64")]
    public void Rain_draws_the_same_picture_on_every_system(string rid)
    {
        CommandResult pack = PackFibers();
        Assert.True(pack.ExitCode == 0, pack.Tail());
        CommandResult build = sdk.Once("build Rain", () => sdk.Dotnet("build", "samples/consumers/Rain/Rain.asmproj", "-c", "Release"));
        Assert.True(build.ExitCode == 0, build.Tail());
        CommandResult run = RunX64(rid, Repo.Sample("consumers", "Rain", "bin", "Release", "libc"), "rain", "300");
        Assert.True(run.ExitCode == 0, run.Output);
        // Windows' C library writes CR LF where the program wrote LF; nothing else may differ.
        byte[] picture = Encoding.UTF8.GetBytes(run.StdOut.Replace("\r\n", "\n"));
        Assert.Equal("04f966ae4f82ef325316c62601c2b29b95626c293139450f254bd8b612faf67c", Convert.ToHexStringLower(SHA256.HashData(picture)));
    }

    /// <summary>
    /// 4,096 fibers at once and 1,365 more in the stacks of finished ones, each asleep two calls deep
    /// with a value of its own in every register (FiberStress): the counts and the sum are the ones
    /// worked out here.
    /// </summary>
    /// <param name="rid">The platform whose build runs.</param>
    [Theory]
    [InlineData("win-x64")]
    [InlineData("linux-x64")]
    [InlineData("osx-x64")]
    public void Fibers_keep_their_stacks_and_registers_apart(string rid)
    {
        CommandResult build = sdk.BuildTestProject("FiberStress");
        Assert.True(build.ExitCode == 0, build.Tail());
        CommandResult run = RunX64(rid, Repo.TestProjectPath("FiberStress", "bin", "Release", "libc"), "fiberstress");

        // Every third worker starts one more, numbered 10,000 higher; the very first to finish finds no
        // free stack yet, because it is still standing on its own.
        long[] first = [.. Enumerable.Range(0, 4096).Select(n => (long)n)], second = [.. first.Where(n => n % 3 == 0 && n != 0).Select(n => n + 10_000)];
        Assert.Equal($"refused {4 + 1}, finished {first.Length + second.Length}, sum {first.Sum() + second.Sum()}, damaged 0, ticks seen by all", run.StdOut.Trim());
    }

    // ---- Silk ----

    /// <summary>
    /// One C# file whose first line names an assembly project: dotnet run builds both, and the picture is
    /// a PNG of the size that was asked for, with something on it.
    /// </summary>
    [Fact]
    public void Silk_draws_its_picture_from_one_csharp_file()
    {
        NeedX64Dotnet("Silk", avx2: true);
        string folder = Directory.CreateDirectory(Path.Combine(RunFolder, "silk")).FullName;
        // --no-cache: the CLI remembers a file it has built, and does not know that the SDK was repacked.
        CommandResult run = sdk.DotnetCommandIn(folder, ["run", "--no-cache", "--file", Repo.Sample("Silk", "silk.cs"), "--", "reef", "40", "480"]);
        Assert.True(run.ExitCode == 0, run.Tail());
        Assert.Contains("reef.png: 480 x 270, 0", run.StdOut);
        byte[] png = File.ReadAllBytes(Path.Combine(folder, "reef.png"));
        Assert.Equal([0x89, .. "PNG\r\n\u001a\n"u8], png[..8]);
        Assert.Equal((480, 270), (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20))));
        int packed = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(33));       // IDAT follows IHDR's 25 bytes
        using var rows = new ZLibStream(new MemoryStream(png, 41, packed), CompressionMode.Decompress);
        using var pixels = new MemoryStream();
        rows.CopyTo(pixels);
        Assert.Equal(270 * (1 + 3 * 480), pixels.Length);
        Assert.True(pixels.ToArray().Distinct().Count() > 100, "the picture is nearly empty");
    }

    /// <summary>
    /// The engine, eight points an instruction, against the same steps in plain C#: every counter and
    /// the last bit of every point, on 17 pictures (OrbitCheck).
    /// </summary>
    [Fact]
    public void Silk_engine_agrees_with_csharp_bit_for_bit()
    {
        NeedX64Dotnet("Silk", avx2: true);
        CommandResult build = sdk.Once("build OrbitCheck", () => sdk.Dotnet("build", "tests/projects/OrbitCheck/OrbitCheck.csproj", "-c", "Release"));
        Assert.True(build.ExitCode == 0, build.Tail());
        CommandResult run = Command.Run("dotnet", [Repo.TestProjectPath("OrbitCheck", "bin", "Release", "net10.0", "OrbitCheck.dll")], Repo.Root);
        Assert.True(run.ExitCode == 0, $"exit {run.ExitCode}: {run.Output}");
        Assert.StartsWith("17 pictures, ", run.StdOut);
    }

    // ---- What the tests above talk to ----

    /// <summary>
    /// A program that runs while the test does: collects what it says and waits for lines of it.
    /// Disposing ends the program, with every process it started.
    /// </summary>
    private sealed class Conversation : IDisposable
    {
        private readonly Process _process;
        private readonly List<string> _lines = [];
        private int _read;

        /// <summary>Starts the program.</summary>
        /// <param name="program">Its path or name.</param>
        /// <param name="arguments">Its arguments, each as one.</param>
        /// <param name="environment">Variables to set, null values to remove; null to inherit all.</param>
        /// <exception cref="System.ComponentModel.Win32Exception">The program could not be started.</exception>
        public Conversation(string program, IEnumerable<string> arguments, IReadOnlyDictionary<string, string?>? environment = null)
        {
            var start = new ProcessStartInfo(program, arguments) { WorkingDirectory = Repo.Root, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach ((string name, string? value) in environment ?? new Dictionary<string, string?>())
            {
                if (value is null) start.Environment.Remove(name);
                else start.Environment[name] = value;
            }

            _process = new Process { StartInfo = start };
            _process.OutputDataReceived += (_, e) => Hear(e.Data);
            _process.ErrorDataReceived += (_, e) => Hear(e.Data);
            _process.Start();
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        /// <summary>Whether the program has ended.</summary>
        public bool HasExited => _process.HasExited;

        /// <summary>Everything it has said, for a failure's message.</summary>
        public string Said
        {
            get
            {
                lock (_lines) return string.Join(Environment.NewLine, _lines);
            }
        }

        /// <summary>Waits for the next line that matches; the ones before it are passed over.</summary>
        /// <param name="pattern">A regular expression.</param>
        /// <returns>The match.</returns>
        /// <remarks>Three minutes: a loaded runner takes a while to restore and build. The test fails when the time is up or the program ends.</remarks>
        public Match WaitFor(string pattern)
        {
            var waited = Stopwatch.StartNew();
            while (true)
            {
                bool over = _process.HasExited || waited.Elapsed > TimeSpan.FromMinutes(3);
                lock (_lines)
                {
                    for (; _read < _lines.Count; _read++)
                    {
                        if (Regex.Match(_lines[_read], pattern) is { Success: true } match)
                        {
                            _read++;
                            return match;
                        }
                    }
                }

                Assert.False(over, $"never said {pattern}: {Said}");
                Thread.Sleep(10);
            }
        }

        /// <summary>Waits for the program's end.</summary>
        /// <returns>Its exit status, or null when it was still running after ten seconds.</returns>
        public int? End() => _process.WaitForExit(TimeSpan.FromSeconds(10)) ? _process.ExitCode : null;

        /// <summary>Ends the program and what it started.</summary>
        public void Dispose()
        {
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
            _process.WaitForExit();
            _process.Dispose();
        }

        private void Hear(string? line)
        {
            if (line is null) return;
            lock (_lines) _lines.Add(line);
        }
    }

    /// <summary>
    /// Postcard on a free port, on Linux itself or in WSL, whose ports Windows can reach. Skips the
    /// calling test where there is neither.
    /// </summary>
    private sealed class PostcardServer : IDisposable
    {
        private readonly Conversation _program;
        private readonly string _pid;

        /// <summary>Starts it and waits for its first line, which says that it listens.</summary>
        public PostcardServer()
        {
            if (LinuxRunner.ExecutableMode == "none") Assert.Skip("No Linux to run Postcard on (ASMSDK_TEST_RUN=none, or neither Linux nor WSL)");
            Port = FreePort();
            string relative = Repo.Relative(Postcard);
            // The shell says its process number and then becomes the program, which so has the same one.
            string command = $"chmod +x '{relative}' && echo $$ && exec './{relative}' {Port}";
            _program = LinuxRunner.ExecutableMode == "native" ? new Conversation("sh", ["-c", command]) : new Conversation("wsl", ["-e", "sh", "-c", command]);
            _pid = _program.WaitFor(@"^\d+$").Value;
            _program.WaitFor($"^postcard: listening on {Port}$");
        }

        /// <summary>The port it listens on.</summary>
        public int Port { get; }

        /// <summary>Asks it to end, as `docker stop` does.</summary>
        /// <returns>Its exit status, or null when it did not end.</returns>
        public int? Stop()
        {
            LinuxRunner.RunShell($"kill -TERM {_pid}");
            return _program.End();
        }

        /// <summary>Ends it, whatever the test did before.</summary>
        /// <remarks>Killing the wsl command on Windows would leave the program running in WSL.</remarks>
        public void Dispose()
        {
            if (!_program.HasExited) LinuxRunner.RunShell($"kill -KILL {_pid}");
            _program.Dispose();
        }
    }

    /// <summary>The web server of a sample, the sample's own program, on a free port of this machine.</summary>
    private sealed class SampleServer : IDisposable
    {
        private readonly Conversation _program;

        /// <summary>Starts it and waits until it says which port it got.</summary>
        /// <param name="assembly">The program's .dll, as a path under samples/.</param>
        /// <exception cref="System.ComponentModel.Win32Exception">There is no dotnet to start it with.</exception>
        /// <remarks>The test fails, with the server's own words, when it ends or says nothing for too long.</remarks>
        public SampleServer(params string[] assembly)
        {
            _program = new Conversation("dotnet", [Repo.Sample(assembly), "--urls", "http://127.0.0.1:0"]);
            try
            {
                Address = new Uri(_program.WaitFor(@"Now listening on: (http://127\.0\.0\.1:\d+)").Groups[1].Value);
            }
            catch
            {
                _program.Dispose();     // nobody disposes what was never constructed, and it would go on running
                throw;
            }
        }

        /// <summary>Where it listens. A browser trusts 127.0.0.1 as it does localhost, so threads need no HTTPS there.</summary>
        public Uri Address { get; }

        /// <summary>Ends it.</summary>
        public void Dispose() => _program.Dispose();
    }

    /// <summary>
    /// Chrome, Chromium or Edge without a window, asked over the DevTools protocol. It gets a profile of its
    /// own, so a developer's browser, with its tabs and logins, stays out of it.
    /// </summary>
    private sealed class Browser : IDisposable
    {
        private readonly Conversation _program;
        private readonly string _page, _tabs;

        /// <summary>Starts it with one page.</summary>
        /// <param name="program">The browser, from <see cref="Find"/>.</param>
        /// <param name="page">The page's address.</param>
        /// <param name="purpose">What tells its profile from others: a folder name under artifacts/test-run.</param>
        public Browser(string program, Uri page, string purpose)
        {
            _page = page.AbsoluteUri;
            string profile = Path.Combine(RunFolder, purpose + "-browser");
            if (Directory.Exists(profile)) Directory.Delete(profile, recursive: true);
            _program = new Conversation(program,
            [
                "--headless=new", "--remote-debugging-port=0", $"--user-data-dir={profile}", "--no-first-run", "--no-default-browser-check",
                // WebGPU on the processor, through the SwiftShader that comes with the browser: a build machine has no
                // graphics chip, and a developer's may be busy. Browsers offer it to no page unless they are told to.
                "--use-webgpu-adapter=swiftshader", "--enable-unsafe-webgpu",
                // The sandbox needs rights that a container and some Linux systems withhold. The only page is our own.
                .. OperatingSystem.IsLinux() ? new[] { "--no-sandbox" } : [],
                _page,
            ]);
            try
            {
                _tabs = $"http://127.0.0.1:{_program.WaitFor(@"DevTools listening on ws://[^/]+:(\d+)/").Groups[1].Value}/json/list";
            }
            catch
            {
                _program.Dispose();     // as in SampleServer
                throw;
            }
        }

        /// <summary>Looks for a browser where its installer puts it.</summary>
        /// <returns>Its path, or its name when it is on PATH; null where there is none.</returns>
        public static string? Find()
        {
            if (OperatingSystem.IsLinux()) return new[] { "google-chrome", "chromium", "microsoft-edge" }.FirstOrDefault(Command.OnPath);
            string[] places = OperatingSystem.IsMacOS()
                ? ["/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge"]
                : [.. from file in new[] { @"Google\Chrome\Application\chrome.exe", @"Microsoft\Edge\Application\msedge.exe" }
                      from folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData }
                      select Path.Combine(Environment.GetFolderPath(folder), file)];
            return places.FirstOrDefault(File.Exists);
        }

        /// <summary>Evaluates JavaScript in the page, once that has loaded, and waits for what it promises.</summary>
        /// <param name="expression">
        /// The JavaScript, as one expression. Its value has to be one that JSON can hold, and not null, which means "not yet" here.
        /// </param>
        /// <param name="cancel">Ends the wait when the test run is stopped.</param>
        /// <returns>The value.</returns>
        /// <exception cref="OperationCanceledException">The run was stopped, or five minutes were over.</exception>
        /// <remarks>The test fails, with the browser's own words, when the JavaScript throws.</remarks>
        public async Task<JsonElement> Evaluate(string expression, CancellationToken cancel)
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            patience.CancelAfter(TimeSpan.FromMinutes(5));      // a browser that hangs answers nothing at all
            using var client = new HttpClient();
            // The browser says that it listens before it has opened the page. Until then an empty page answers, and that
            // one is "complete" too. So the expression begins behind a look at where it is, in the same question: between
            // two questions the page can arrive, and the expression would begin before the page has any of its elements.
            string question = $"location.href === {JsonSerializer.Serialize(_page)} && document.readyState === \"complete\" ? ({expression}) : null";
            while (true)
            {
                using JsonDocument tabs = JsonDocument.Parse(await client.GetStringAsync(_tabs, patience.Token));
                JsonElement tab = tabs.RootElement.EnumerateArray().FirstOrDefault(tab => tab.GetProperty("type").GetString() == "page" && tab.GetProperty("url").GetString() == _page);
                if (tab.ValueKind == JsonValueKind.Object)
                {
                    using var socket = new ClientWebSocket();
                    await socket.ConnectAsync(new Uri(tab.GetProperty("webSocketDebuggerUrl").GetString()!), patience.Token);
                    if (await Ask(socket, question, patience.Token) is { ValueKind: not JsonValueKind.Null } value) return value;
                }

                await Task.Delay(50, patience.Token);
            }
        }

        /// <summary>Ends the browser and the processes it started.</summary>
        public void Dispose() => _program.Dispose();

        /// <summary>Sends one expression and reads the next message, which is its answer: nobody asked for events.</summary>
        /// <param name="socket">The page's DevTools connection.</param>
        /// <param name="expression">The JavaScript.</param>
        /// <param name="cancel">Ends the wait.</param>
        /// <returns>The value it came to, or null when the browser had no page to ask at that moment.</returns>
        /// <exception cref="WebSocketException">The browser ended.</exception>
        private static async Task<JsonElement?> Ask(ClientWebSocket socket, string expression, CancellationToken cancel)
        {
            var question = new { id = 1, method = "Runtime.evaluate", @params = new { expression, awaitPromise = true, returnByValue = true } };
            await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(question), WebSocketMessageType.Text, endOfMessage: true, cancel);
            using var text = new MemoryStream();
            byte[] buffer = new byte[65536];
            ValueWebSocketReceiveResult part;
            do
            {
                part = await socket.ReceiveAsync(buffer.AsMemory(), cancel);
                text.Write(buffer, 0, part.Count);
            }
            while (!part.EndOfMessage);

            string said = Encoding.UTF8.GetString(text.ToArray());
            using JsonDocument answer = JsonDocument.Parse(said);
            if (!answer.RootElement.TryGetProperty("result", out JsonElement result)) return null;     // "Cannot find default execution context"
            Assert.False(result.TryGetProperty("exceptionDetails", out _), said);
            return result.GetProperty("result").GetProperty("value").Clone();       // it has to outlive the document
        }
    }

    /// <summary>One connection to a web server, down to the bytes: HttpClient would hide what these tests ask about.</summary>
    /// <param name="port">The server's port on this machine.</param>
    private sealed class Visitor(int port) : IDisposable
    {
        private readonly TcpClient _client = Connect(port);
        private readonly List<byte> _heard = [];

        /// <summary>Connects, and tries again for some seconds: WSL opens Windows' side of a port a moment after its own.</summary>
        /// <param name="port">The port.</param>
        /// <returns>The connection.</returns>
        /// <exception cref="SocketException">Nobody listens there.</exception>
        private static TcpClient Connect(int port)
        {
            for (var waited = Stopwatch.StartNew(); ; Thread.Sleep(50))
            {
                try
                {
                    return new TcpClient("127.0.0.1", port) { NoDelay = true, ReceiveTimeout = 10_000 };
                }
                catch (SocketException) when (waited.Elapsed < TimeSpan.FromSeconds(10))
                {
                }
            }
        }

        /// <summary>Sends text as it is, in one write.</summary>
        /// <param name="text">The request, or a part of one.</param>
        public void Say(string text) => _client.GetStream().Write(Encoding.ASCII.GetBytes(text));

        /// <summary>Reads the next answer and unpacks its body.</summary>
        /// <param name="headOnly">True for a HEAD request's answer, whose Content-Length is not followed by a body.</param>
        /// <returns>The status line, the Content-Type and the body.</returns>
        /// <exception cref="EndOfStreamException">The server closed the connection first.</exception>
        /// <exception cref="IOException">Nothing came for ten seconds.</exception>
        public (string Status, string Type, byte[] Body) Answer(bool headOnly = false)
        {
            int end;
            while ((end = CollectionsMarshal.AsSpan(_heard).IndexOf("\r\n\r\n"u8)) < 0) More();
            string[] head = Encoding.ASCII.GetString(CollectionsMarshal.AsSpan(_heard)[..end]).Split("\r\n");
            string Field(string name) => head.First(line => line.StartsWith(name + ": ", StringComparison.Ordinal))[(name.Length + 2)..];
            Assert.Equal("gzip", Field("Content-Encoding"));
            int length = headOnly ? 0 : int.Parse(Field("Content-Length"), CultureInfo.InvariantCulture);
            while (_heard.Count < end + 4 + length) More();
            byte[] body = [.. _heard.Skip(end + 4).Take(length)];
            _heard.RemoveRange(0, end + 4 + length);
            using var plain = new MemoryStream();
            using (var gzip = new GZipStream(new MemoryStream(body), CompressionMode.Decompress)) gzip.CopyTo(plain);
            return (head[0], Field("Content-Type"), plain.ToArray());
        }

        /// <summary>Whether the server has closed the connection after its last answer.</summary>
        /// <returns>True when nothing more comes; a reset counts too.</returns>
        public bool IsClosed()
        {
            try
            {
                return _heard.Count == 0 && _client.GetStream().ReadByte() < 0;
            }
            catch (IOException e) when (e.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset })
            {
                return true;
            }
        }

        /// <summary>Closes the connection.</summary>
        public void Dispose() => _client.Dispose();

        private void More()
        {
            byte[] buffer = new byte[65536];
            int count = _client.GetStream().Read(buffer);
            if (count == 0) throw new EndOfStreamException("the server closed the connection");
            _heard.AddRange(buffer[..count]);
        }
    }
}
