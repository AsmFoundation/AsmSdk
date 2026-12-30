using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

// The three screensavers (samples/Screensavers): Every pixel is real, The Horde and The Folding War. Their modules, the server,
// the page that plays them, and the site's pages, which play the same files in a frame.
public sealed partial class ExampleGalleryTests
{
    /// <summary>The savers by the names of their modules, which are also what the page's address ends with, and the folder of each module's project.</summary>
    /// <remarks>Not a field: the list of the site's files is one, in another file of this class, and C# does not say which file's fields are there first.</remarks>
    private static (string Name, string Folder)[] Savers => [("pixels", "Pixels"), ("horde", "Horde"), ("war", "War")];

    /// <summary>A figure of the site that plays a saver, with its script, as it stands in the page's Markdown.</summary>
    [GeneratedRegex("""<figure class="ex-shot ex-saver" data-show="(?<name>\w+)">.*?</figure>\n<script type="module" src="media/[^"]+"></script>""", RegexOptions.Singleline)]
    private static partial Regex SaverFigure { get; }

    /// <summary>A module of the savers, as the samples' build left it.</summary>
    /// <param name="saver">Which one, from <see cref="Savers"/>.</param>
    /// <returns>Its path under samples/, with slashes.</returns>
    private static string SaverModule((string Name, string Folder) saver) => $"Screensavers/{saver.Folder}/bin/Release/freestanding/browser-wasm/{saver.Name}.wasm";

    /// <summary>The files of the savers' page, without the modules. A new one is in the list as soon as it is in the folder.</summary>
    /// <returns>Their names.</returns>
    private static IEnumerable<string> SaverFiles() => Directory.GetFiles(Repo.Sample("Screensavers", "Web", "wwwroot")).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal);

    /// <summary>
    /// The three modules under Node (samples/Screensavers/check.mjs): one thread against four to the last bit, helpers that are
    /// woken for nothing, and the rules of each world. No grain is lost, nobody is inside the wall, and the soldiers are sorted
    /// from back to front.
    /// </summary>
    [Fact]
    public void Screensavers_modules_pass_their_checks()
    {
        RequireSamples();
        if (!Command.OnPath("node")) Assert.Skip("No Node on PATH to run the modules of the screensavers here");
        CommandResult run = Command.Run("node", [Repo.Sample("Screensavers", "check.mjs")], Repo.Root);
        Assert.True(run.ExitCode == 0, run.Output);
        // So many lines for each module: a check that no longer runs would be missed without a word.
        Assert.Equal([4, 6, 6], Savers.Select(saver => Regex.Count(run.StdOut, $"^ok     {saver.Name}: ", RegexOptions.Multiline)));
    }

    /// <summary>
    /// The server sends every file of the page and the three modules, each with the two headers that threads need, with a type
    /// that a browser accepts, and with the order to ask again each time.
    /// </summary>
    /// <returns>A task that ends with the last answer.</returns>
    [Fact]
    public async Task Screensavers_server_sends_the_modules_and_the_headers_for_threads()
    {
        RequireSamples();
        CancellationToken cancel = TestContext.Current.CancellationToken;
        (string Path, string Type, string File)[] files =
        [
            ("/", "text/html", "Screensavers/Web/wwwroot/index.html"),
            .. SaverFiles().Select(file => ($"/{file}", file.EndsWith(".html", StringComparison.Ordinal) ? "text/html" : "text/javascript", $"Screensavers/Web/wwwroot/{file}")),
            .. Savers.Select(saver => ($"/{saver.Name}.wasm", "application/wasm", SaverModule(saver))),
        ];
        using var server = new SampleServer("Screensavers", "Web", "bin", "Release", "net10.0", "screensavers.dll");
        using var client = new HttpClient { BaseAddress = server.Address };
        foreach ((string path, string type, string file) in files)
        {
            using HttpResponseMessage answer = await client.GetAsync(path, cancel);
            Assert.True(answer.StatusCode == HttpStatusCode.OK, $"{path}: {answer.StatusCode}");
            Assert.Equal(type, answer.Content.Headers.ContentType?.MediaType);
            Assert.Equal(File.ReadAllBytes(Repo.Sample(file.Split('/'))), await answer.Content.ReadAsByteArrayAsync(cancel));
            Assert.Equal("same-origin", Assert.Single(answer.Headers.GetValues("Cross-Origin-Opener-Policy")));
            Assert.Equal("require-corp", Assert.Single(answer.Headers.GetValues("Cross-Origin-Embedder-Policy")));
            Assert.Equal("no-cache", answer.Headers.CacheControl?.ToString());
        }
    }

    /// <summary>
    /// Plays one saver after the other, as the buttons do, and tells for each whether its picture is there and moves. Before that
    /// it asks what draws in this browser.
    /// </summary>
    private const string EverySaver = """
        (async () => {
          const wait = (ms) => new Promise((done) => setTimeout(done, ms));
          const test = document.createElement("canvas").getContext("webgl2"), names = test?.getExtension("WEBGL_debug_renderer_info");
          const chip = !test ? "none" : names ? test.getParameter(names.UNMASKED_RENDERER_WEBGL) : "unknown";
          if (!test || /swiftshader|llvmpipe|basic render|software/i.test(chip)) return { chip, plays: false };
          const small = new OffscreenCanvas(64, 36).getContext("2d", { willReadFrequently: true });
          const picture = () => { small.drawImage(document.querySelector("canvas"), 0, 0, 64, 36); return [...small.getImageData(0, 0, 64, 36).data].filter((_, i) => i % 4 < 3); };
          const savers = {};
          for (const name of ["pixels", "horde", "war"]) {
            window.told = window.failed = undefined;
            location.hash = name;
            for (const end = Date.now() + 80_000; !window.told && !window.failed; await wait(50)) if (Date.now() > end) throw new Error(`${name} did not begin to play`);
            if (window.failed) throw new Error(`${name}: ${window.failed}`);
            let first = picture();
            for (let i = 0; i < 100 && Math.max(...first) <= 20; i++) { await wait(50); first = picture(); }     // it begins in the dark, and gets brighter slowly
            await wait(700);
            const second = picture();
            savers[name] = { bright: Math.max(...first), moved: first.filter((one, i) => Math.abs(one - second[i]) > 2).length, threads: window.told.threads, title: document.title };
          }
          return { chip, plays: true, isolated: crossOriginIsolated, savers };
        })()
        """;

    /// <summary>
    /// The page plays all three in a browser without a window, with threads. A machine without a graphics chip skips this: a
    /// browser that draws in software needs seconds for a picture of these.
    /// </summary>
    /// <returns>A task that ends when all three have been seen.</returns>
    [Fact]
    public async Task Screensavers_play_in_a_browser()
    {
        RequireSamples();
        string? program = Browser.Find();
        if (program is null) Assert.Skip("No Chrome, Chromium or Edge to play the screensavers with here");
        using var server = new SampleServer("Screensavers", "Web", "bin", "Release", "net10.0", "screensavers.dll");
        using var browser = new Browser(program, new Uri(server.Address, "?threads=4&seed=3"), "screensavers");
        JsonElement page = await browser.Evaluate(EverySaver, TestContext.Current.CancellationToken);
        if (!page.GetProperty("plays").GetBoolean()) Assert.Skip($"No graphics chip to play the screensavers with here: {page.GetProperty("chip").GetString()}");
        Assert.True(page.GetProperty("isolated").GetBoolean(), "the two headers did not isolate the page");
        Assert.Equal(["Every pixel is real", "The Horde", "The Folding War"], page.GetProperty("savers").EnumerateObject().Select(saver => saver.Value.GetProperty("title").GetString()));
        Assert.All(page.GetProperty("savers").EnumerateObject(), saver =>
        {
            Assert.Equal(4, saver.Value.GetProperty("threads").GetInt32());
            Assert.True(saver.Value.GetProperty("bright").GetInt32() > 20, $"{saver.Name} is dark");
            Assert.True(saver.Value.GetProperty("moved").GetInt32() > 40, $"{saver.Name} does not move");
        });
    }

    /// <summary>
    /// The site's pages have the figure that plays: a click puts the saver of that page into a frame, and the service worker's
    /// headers isolate it there. The server has a small page in the saver's place that says what it was asked for.
    /// </summary>
    /// <returns>A task that ends when all three figures have been tried.</returns>
    [Fact]
    public async Task Pages_play_the_screensavers()
    {
        RequireSamples();
        string? program = Browser.Find();
        if (program is null) Assert.Skip("No Chrome, Chromium or Edge to open the screensavers' pages with here");
        var page = new StringBuilder("<!doctype html><meta charset=\"utf-8\"><title>The savers</title><article>\n");
        foreach ((string name, _) in Savers)
        {
            Match figure = SaverFigure.Match(File.ReadAllText(Page($"{name}.md")).ReplaceLineEndings("\n"));
            Assert.True(figure.Success && figure.Groups["name"].Value == name, $"docs/examples/{name}.md has no figure that plays {name}");
            page.AppendLine(figure.Value);
        }

        using var server = new DocsServer(new Dictionary<string, string>
        {
            ["/examples/savers.html"] = page.ToString(),
            ["/examples/media/screensavers/index.html"] = "<!doctype html><script>new BroadcastChannel('saver').postMessage([location.hash, crossOriginIsolated])</script>",
        });
        using var browser = new Browser(program, new Uri(server.Address, "examples/savers.html"), "savers");
        JsonElement told = await browser.Evaluate("""
            (async () => {
              const channel = new BroadcastChannel("saver"), said = [], links = [...document.querySelectorAll("figcaption a")].map((link) => new URL(link.href).hash);
              for (const start of document.querySelectorAll(".ex-start")) {
                const answer = new Promise((resolve) => { channel.onmessage = ({ data }) => resolve(data); });
                start.click();
                said.push(await answer);
              }
              return { said, links, films: document.querySelectorAll("video").length };
            })()
            """, TestContext.Current.CancellationToken);
        Assert.Equal(["#pixels", "#horde", "#war"], told.GetProperty("said").EnumerateArray().Select(answer => answer[0].GetString()));
        Assert.All(told.GetProperty("said").EnumerateArray(), answer => Assert.True(answer[1].GetBoolean(), "headers.js did not isolate a frame"));
        Assert.Equal(["#pixels", "#horde", "#war"], Texts(told.GetProperty("links")));
        Assert.Equal(0, told.GetProperty("films").GetInt32());
    }

    /// <summary>
    /// The README leads somewhere, and the pages say what is true of the files: how large each module is. The sizes are in
    /// kilobytes with one digit after the point, as the pages write them.
    /// </summary>
    [Fact]
    public void Screensavers_pages_tell_the_size_of_their_modules_and_link_to_what_exists()
    {
        RequireSamples();
        LinksLeadSomewhere(File.ReadAllText(Repo.Sample("Screensavers", "README.md")).ReplaceLineEndings("\n"));
        Assert.All(Savers, saver =>
        {
            string size = (new FileInfo(Repo.Sample(SaverModule(saver).Split('/'))).Length / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Contains($"{size} KB", Regex.Replace(File.ReadAllText(Page($"{saver.Name}.md")), @"\s+", " "));
        });
    }
}
