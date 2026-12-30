using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

// What stands at the top of the example pages (docs/examples): each program, or its core in WebAssembly, in the reader's browser.
public sealed partial class ExampleGalleryTests
{
    /// <summary>
    /// The files that the pages run and that come from a sample: the page's copy, under docs/examples/media, and
    /// where the sample has it. A module is the one that the samples' build has just made.
    /// </summary>
    private static readonly (string Page, string Sample)[] PageFiles =
    [
        ("clear/clear.wasm", "Clear/Page/bin/Release/freestanding/browser-wasm/clear.wasm"),
        ("colors/vec.wasm", "Colors/Page/bin/Release/freestanding/browser-wasm/vec.wasm"),
        ("colors/colors.txt", "Colors/App/colors.txt"),
        ("cycles/probes.wasm", "Cycles/Page/bin/Release/freestanding/browser-wasm/probes.wasm"),
        ("fibers/rain.wasm", "Fibers/Page/bin/Release/freestanding/browser-wasm/rain.wasm"),
        ("gears/index.html", "Gears/Web/wwwroot/index.html"),
        ("gears/gears.mjs", "Gears/Web/wwwroot/gears.mjs"),
        ("gears/gpu.mjs", "Gears/Web/wwwroot/gpu.mjs"),
        ("gears/helper.mjs", "Gears/Web/wwwroot/helper.mjs"),
        ("gears/gravity.wasm", "Gears/Gravity/bin/Release/freestanding/browser-wasm/gravity.wasm"),
        ("gears/gravity.relaxed.wasm", "Gears/Relaxed/bin/Release/freestanding/browser-wasm/gravity.relaxed.wasm"),
        ("guard/suspects.asm", "Guard/Suspects/suspects.asm"),
        ("live/scene.wasm", "Live/Page/bin/Release/freestanding/browser-wasm/scene.wasm"),
        .. SaverFiles().Select(file => ($"screensavers/{file}", $"Screensavers/Web/wwwroot/{file}")),
        .. Savers.Select(saver => ($"screensavers/{saver.Name}.wasm", SaverModule(saver))),
        ("silk/orbit.wasm", "Silk/Orbit/bin/Release/freestanding/browser-wasm/orbit.wasm"),
        ("sprint/bars.wasm", "Sprint/Page/bin/Release/freestanding/browser-wasm/bars.wasm"),
    ];

    /// <summary>A page's live figure with its script, as it stands in the page's Markdown. "name" is what tells it from the others.</summary>
    [GeneratedRegex("""<figure class="ex-shot ex-live ex-(?<name>\w+)">.*?</figure>\n<script type="module" src="media/[^"]+"></script>""", RegexOptions.Singleline)]
    private static partial Regex LiveFigure { get; }

    /// <summary>The page's part of the documentation: docs/examples, or a file in it.</summary>
    /// <param name="parts">The way there.</param>
    /// <returns>The full path.</returns>
    private static string Page(params string[] parts) => Path.Combine([Repo.Root, "docs", "examples", .. parts]);

    /// <summary>
    /// The pages run the samples' own files and modules, byte for byte. Who changes a sample copies them again: the
    /// message says from where.
    /// </summary>
    [Fact]
    public void Pages_run_the_files_of_the_samples()
    {
        RequireSamples();
        Assert.All(PageFiles, file =>
        {
            byte[] sample = File.ReadAllBytes(Repo.Sample(file.Sample.Split('/')));
            string page = Page(["media", .. file.Page.Split('/')]);
            Assert.True(File.Exists(page) && sample.AsSpan().SequenceEqual(File.ReadAllBytes(page)), $"docs/examples/media/{file.Page} is not samples/{file.Sample}: copy it");
        });

        // Postcard's pages are packed with the compressor of the .NET that builds them, and another version may write other
        // bytes for the same file. So this module is checked by what it answers.
        if (!Command.OnPath("node")) Assert.Skip("The other files are the samples'. No Node on PATH to ask Postcard's module here");
        CommandResult answers = Command.Run("node", [Repo.Sample("Postcard", "Page", "check.mjs"), Page("media", "postcard", "postcard.wasm")], Repo.Root);
        Assert.True(answers.ExitCode == 0, answers.Output);
    }

    /// <summary>
    /// Each WebAssembly version does what the original does. A script next to it says so, with a reference of its own:
    /// the C# version's rules, or the formulas in double precision.
    /// </summary>
    /// <param name="folder">The version's folder under samples/.</param>
    /// <param name="says">What its script prints when everything is right.</param>
    [Theory]
    [InlineData("Clear/Page", "160 pictures, all of them right")]
    [InlineData("Colors/Page", "80 lengths, every distance right")]
    [InlineData("Postcard/Page", "every answer is right")]
    [InlineData("Silk/Orbit", "4 shapes, each one the formulas'")]
    [InlineData("Sprint/Page", "2000 links, every picture is the C# one")]
    public void Pages_versions_do_what_the_originals_do(string folder, string says)
    {
        RequireSamples();
        if (!Command.OnPath("node")) Assert.Skip("No Node on PATH to run the WebAssembly versions here");
        CommandResult run = Command.Run("node", [Repo.Sample([.. folder.Split('/'), "check.mjs"])], Repo.Root);
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Equal(says, run.StdOut.Trim());
    }

    /// <summary>
    /// A project inside another project's folder is no part of it. The two build at the same time, and what the inner one
    /// writes would be the outer one's files. An include file in Page/obj made the next build assemble Postcard's program
    /// again, wherever the inner project had finished later.
    /// </summary>
    [Fact]
    public void Samples_take_nothing_from_a_project_inside_their_folder()
    {
        RequireSamples();
        string[] projects = Directory.GetFiles(Path.Combine(Repo.Root, "samples"), "*.asmproj", SearchOption.AllDirectories);
        (string Outer, string Folder)[] nested = [.. from outer in projects
                                                    from inner in projects
                                                    let folder = Path.GetRelativePath(Path.GetDirectoryName(outer)!, Path.GetDirectoryName(inner)!).Replace('\\', '/')
                                                    where folder != "." && !folder.StartsWith("../", StringComparison.Ordinal) && folder != ".."
                                                    select (outer, folder + "/")];
        Assert.NotEmpty(nested);
        Assert.All(nested, pair =>
        {
            CommandResult items = sdk.Dotnet("msbuild", pair.Outer, "-getItem:Compile", "-getItem:None");
            Assert.True(items.ExitCode == 0, items.Tail());
            using JsonDocument json = JsonDocument.Parse(items.StdOut);
            Assert.DoesNotContain(json.RootElement.GetProperty("Items").EnumerateObject().SelectMany(type => type.Value.EnumerateArray()),
                item => item.GetProperty("Identity").GetString()!.Replace('\\', '/').StartsWith(pair.Folder, StringComparison.Ordinal));
        });
    }

    /// <summary>
    /// The page about Live has a small assembler of its own, for the lines that a reader changes. For each of its looks it
    /// makes the module that AsmSdk builds from the same lines, byte for byte.
    /// </summary>
    [Fact]
    public void Live_page_assembles_as_the_sdk_does()
    {
        RequireSamples();
        if (!Command.OnPath("node")) Assert.Skip("No Node on PATH to run the page's assembler here");
        string copy = CopySample("Live", "live-page"), check = Repo.Sample("Live", "Page", "check.mjs"), looks = Path.Combine(copy, "looks");
        CommandResult write = Command.Run("node", [check, "write", looks, Repo.Sample("Live", "Page", "scene.wasm.s")], Repo.Root);
        Assert.True(write.ExitCode == 0, write.Output);
        string[] names = write.StdOut.Trim().Split(' ');
        Assert.Equal(["soft", "rings", "skin"], names);
        Assert.All(names, name =>
        {
            string folder = Path.Combine(looks, name);
            File.Copy(Repo.Sample("Live", "Page", "LivePage.asmproj"), Path.Combine(folder, "LivePage.asmproj"));
            CommandResult build = sdk.DotnetIn(folder, ["build", "-c", "Release"]);
            Assert.True(build.ExitCode == 0, build.Tail());
            string[] module = ["bin", "Release", "freestanding", "browser-wasm", "scene.wasm"];
            CommandResult compare = Command.Run("node", [check, "compare", Repo.Sample(["Live", "Page", .. module]), name, Path.Combine([folder, .. module])], Repo.Root);
            Assert.True(compare.ExitCode == 0, compare.Output);
        });
    }

    /// <summary>
    /// The page about Guard shows recorded output. It is what the program prints here, apart from the values that happened
    /// to be in a register.
    /// </summary>
    [Fact]
    public void Guard_page_shows_what_the_check_prints()
    {
        RequireSamples();
        if (Repo.HostRid is not ("win-x64" or "linux-x64")) Assert.Skip($"The page has the lists of Windows and Linux x64, and this is {Repo.HostRid}");
        CommandResult report = RunSample(["Guard", "Check", "bin", "Release", "net10.0", "check.dll"]);
        Assert.True(report.ExitCode == 0, report.Output);
        if (!report.StdOut.Contains("vzeroupper is missing", StringComparison.Ordinal)) Assert.Skip("This processor cannot say whether vzeroupper is missing");
        Assert.Equal(WithoutValues(File.ReadAllText(Page("media", "guard", $"{Repo.HostRid}.txt"))), WithoutValues(report.StdOut));

        static string WithoutValues(string text) => Regex.Replace(text.ReplaceLineEndings("\n"), "0x[0-9A-F]+ (went in|came out)", "$1").Trim();
    }

    /// <summary>
    /// Tries every live figure as a reader would, one after another, and tells what came of it. The page has all of them,
    /// taken from the Markdown of the example pages.
    /// </summary>
    private const string EveryFigure = """
        (async () => {
          const wait = (ms) => new Promise((done) => setTimeout(done, ms));
          const until = async (what, done) => {
            for (const end = Date.now() + 60_000; ; await wait(20)) {
              const got = await done();
              if (got) return got;
              if (Date.now() > end) throw new Error(`${what} took more than a minute. Figures that gave up said: ${said.join("; ") || "nothing"}`);
            }
          };
          const figures = Object.fromEntries([...document.querySelectorAll(".ex-live")].map((figure) => [figure.classList[2].slice(3), figure])), told = {};
          const change = (input, value) => { input.value = value; input.dispatchEvent(new Event("input")); };
          for (const [name, figure] of Object.entries(figures)) {
            figure.scrollIntoView();                    // what nobody sees does not run
            if (name === "gears" || (name === "clear" && !document.createElement("video").canPlayType('video/mp4; codecs="avc1.4d401f"'))) continue;
            await until(name, () => figure.classList.contains("ex-on"));
            const numbers = figure.querySelector(".ex-numbers"), find = (what) => figure.querySelector(what);
            const all = (what) => [...figure.querySelectorAll(what)];
            told[name] = await {
              carry: async () => {
                // It once lost its last columns on an ordinary laptop: between the site's two menus there were 650 pixels, and it
                // went by the window's 1280. So it gets every width that a page can give it, from a small phone's on. The site's
                // letters are wider than others, and with others everything would fit.
                if (!(await document.fonts.load('500 1em "Martian Mono"')).length) throw new Error("the site's letters are missing, so no width says anything");
                return ["x64", "arm64"].map((cpu) => {
                  find(`button[data-cpu="${cpu}"]`).click();        // begins again, with two new numbers
                  const number = (row) => BigInt("0x" + [...find("table").rows[row].cells].slice(1).map((cell) => cell.textContent).join(""));
                  const sum = (number(1) + number(2)).toString(16).padStart(24, "0"), step = find('button[data-do="step"]'), cut = [];
                  let steps = 0;
                  while (numbers.textContent.startsWith("part") && steps < 100) { step.click(); steps++; }
                  for (let width = 288; width <= 1010; width++) {
                    figure.style.width = `${width}px`;
                    if (all("pre, .ex-parts, .ex-parts > *").some((part) => part.scrollWidth > part.clientWidth + 1)) cut.push(width);
                  }
                  figure.style.width = "";
                  return `${steps} steps, ${numbers.textContent.replaceAll(" ", "") === sum ? "right" : `${numbers.textContent} and not ${sum}`}, ${cut.length ? `cut off at ${cut.length} widths from ${cut[0]} to ${cut.at(-1)}` : "nothing cut off"}`;
                });
              },
              clear: async () => {
                await until(name, () => numbers.textContent.includes("ms a picture"));
                const chosen = new DataTransfer(), input = find('input[type="file"]');
                chosen.items.add(new File(["not a film"], "holiday.mp4", { type: "video/mp4" }));
                input.files = chosen.files;
                input.dispatchEvent(new Event("change"));
                await until(name, () => !numbers.textContent.includes("ms a picture"));
                await wait(400);                        // the film from before goes on, and may not write over the message
                return numbers.textContent;
              },
              colors: () => ["#8c5a3c", "#1f8a8a", "#e8a0b4", "#000000"].map((hex) => {
                change(find("input"), hex);
                return `${hex} is ${find("strong").textContent}, then ${all("li").map((item) => item.textContent).join(", ")}`;
              }),
              postcard: async () => {
                const frame = find("iframe"), title = () => frame.contentDocument?.title, first = title();
                await until(name, () => all(".ex-log li").length === 4);
                const log = all(".ex-log li").map((line) => line.querySelector(".ex-ask").textContent + " " + line.querySelector(".ex-good").textContent).sort();
                find("form").requestSubmit();
                await until(name, () => title() && title() !== first);
                return { titles: [first, title()], log, back: frame.contentDocument.querySelector("a").pathname };
              },
              sprint: () => { change(find("input"), "Tea=1&B%26B=2.5"); return decodeURIComponent(find(".ex-chart img").src); },
              guard: () => all("button[data-system]").map((system) => {
                system.click();
                return all("button[data-name]").map((button) => {
                  button.click();
                  return [button.dataset.name, button.querySelector("b").textContent, find(".ex-says").textContent, all(".ex-blame").map((line) => line.textContent.trim()).join("|")];
                });
              }),
              cycles: async () => {
                await until(name, () => numbers.textContent.includes("instructions in"));
                return all("tbody tr").map((row) => [...row.cells].slice(0, 3).map((cell) => cell.textContent));
              },
              rain: async () => {
                const { Fibers } = await import("./media/fibers/fibers.js"), fibers = new Fibers();
                const { instance: { exports } } = await WebAssembly.instantiateStreaming(fetch("media/fibers/rain.wasm"), { fibers: fibers.imports });
                fibers.table = exports.__indirect_function_table;
                exports.rain_begin();
                for (let i = 0; i < 300; i++) await fibers.tick();
                const at = (from) => Array.from(new Uint8Array(exports.memory.buffer, from, 4080));
                const picture = { letters: at(exports.rain_letters()), light: at(exports.rain_light()), alive: fibers.count };
                exports.rain_guest(120 * 30 + 5);       // from line 30: four letters, and it is over
                await fibers.tick();
                const guest = [fibers.count];
                for (let i = 0; i < 5; i++) await fibers.tick();
                return { ...picture, guest: [...guest, fibers.count] };
              },
              scene: async () => {
                const canvas = find("canvas"), pen = canvas.getContext("2d"), says = [], sums = [];
                const picture = () => pen.getImageData(0, 0, canvas.width, canvas.height).data.reduce((sum, byte) => sum + byte, 0);
                for (const text of ["local.get 0\nf32x4.sqr", "local.get 0\nf32x4.mul", "local.get 0\nlocal.get 1", "f32.const 0.5\nf32x4.splat", "local.get 0"]) {
                  change(find("textarea"), text);
                  says.push(numbers.textContent.replace(/[\d.]+ ms/, "N ms"));
                  const before = picture();
                  await until(name, () => picture() !== before);        // the balls move, so every picture is another one
                  sums.push(picture());
                }
                return { says, sums };
              },
              silk: async () => {
                const million = () => Number(/^[\d,]+/.exec(numbers.textContent)?.[0].replaceAll(",", "") ?? 0);
                await until(name, () => million() > 20);
                const [slider] = all("input");
                change(slider, "1.25");
                await until(name, () => numbers.textContent.includes("pixels: pull on"));  // with these numbers it shrinks to a few dots
                return find("code").textContent;
              },
            }[name]();
          }

          // A figure that cannot go on shows its picture again and says so, once.
          const { giveUp } = await import("./media/live.js"), { sprint } = figures;
          for (let i = 0; i < 2; i++) giveUp(sprint, "only a test");
          told.recording = `${[...sprint.classList].includes("ex-on")}, ${sprint.querySelector(".ex-cloud").hidden}, ${sprint.querySelector(".wasm-demo-bar").hidden}, ${sprint.querySelector("figcaption").textContent.split("this is a recording").length - 1}`;

          // Gears: the button opens a frame, and the service worker's headers isolate it inside this ordinary page. The
          // server has a page in the example's place that says whether they did: the example has a test of its own.
          const channel = new BroadcastChannel("probe");
          channel.onmessage = ({ data }) => { told.gears = data; };
          document.querySelector(".ex-start").click();
          await until("gears", () => "gears" in told);
          return told;
        })()
        """;

    /// <summary>
    /// The example pages in a browser without a window: every live figure starts from the page's own markup and scripts,
    /// and does what the page says of it. Rain's 300th picture is the program's, down to the last byte. The search in
    /// SQLite finds the names that the C# program finds. A line that does not assemble is named, while the picture goes on.
    /// </summary>
    /// <returns>A task that ends when all figures have been tried.</returns>
    [Fact]
    public async Task Pages_run_in_a_browser()
    {
        RequireSamples();
        string? program = Browser.Find();
        if (program is null) Assert.Skip("No Chrome, Chromium or Edge to open the example pages with here");
        // Some machines ask for less motion, such as GitHub's Macs and Windows servers. Nothing moves by itself then, and this
        // test waits for things that move. So its page gives the answer to that question. It also keeps the reasons of
        // figures that give up, because nobody reads the console here. It looks as the site does: DocFX's own style sheet is
        // not here, and the one rule of it that every measure builds on stands in front of the site's.
        var page = new StringBuilder("<!doctype html><meta charset=\"utf-8\"><title>The live figures</title><style>*, ::before, ::after { box-sizing: border-box; }</style><link rel=\"stylesheet\" href=\"/template/public/main.css\"><script>matchMedia = () => ({ matches: false }); const said = []; console.warn = (...what) => said.push(what.join(' '));</script><article>\n");
        var names = new List<string>();
        foreach (string file in Directory.GetFiles(Page(), "*.md").Order(StringComparer.Ordinal))
        {
            foreach (Match figure in LiveFigure.Matches(File.ReadAllText(file).ReplaceLineEndings("\n")))
            {
                page.AppendLine(figure.Value);
                names.Add(figure.Groups["name"].Value);
            }
        }

        Assert.Equal(["carry", "clear", "colors", "cycles", "rain", "guard", "scene", "postcard", "silk", "sprint"], names);
        // Gears' figure is made by its script, from the picture in the README that the page includes.
        page.AppendLine("<p><img src=\"/examples/media/gears.jpg\"></p>").AppendLine(Regex.Match(File.ReadAllText(Page("gears.md")), "<script.*</script>").Value);

        using var server = new DocsServer(new Dictionary<string, string>
        {
            ["/examples/all.html"] = page.ToString(),
            ["/examples/media/gears/index.html"] = "<!doctype html><script>new BroadcastChannel('probe').postMessage(crossOriginIsolated)</script>",
        });
        using var browser = new Browser(program, new Uri(server.Address, "examples/all.html"), "pages");
        JsonElement told = await browser.Evaluate(EveryFigure, TestContext.Current.CancellationToken);

        // Five parts, and what stands in front of the loop and behind it. ARM64 needs two instructions more to add to memory.
        Assert.Equal([$"{1 + 5 * 6 + 1} steps, right, nothing cut off", $"{1 + 5 * 8 + 1} steps, right, nothing cut off"], Texts(told.GetProperty("carry")));
        if (told.TryGetProperty("clear", out JsonElement clear)) Assert.Equal("The browser cannot play this film.", clear.GetString());
        Assert.Equal("false, true, true, 1", told.GetProperty("recording").GetString());

        CommandResult colors = RunSample(["Colors", "App", "bin", "Release", "net10.0", "colors.dll"], "#8c5a3c", "#1f8a8a", "#e8a0b4", "#000000");
        Assert.Equal(colors.StdOut.ReplaceLineEndings("\n").Trim().Split('\n'), Texts(told.GetProperty("colors")));

        JsonElement rain = told.GetProperty("rain");
        Assert.Equal("04f966ae4f82ef325316c62601c2b29b95626c293139450f254bd8b612faf67c", Convert.ToHexStringLower(SHA256.HashData(AsRainPrints(rain))));
        Assert.Equal(161, rain.GetProperty("alive").GetInt32());
        Assert.Equal([162, 161], rain.GetProperty("guest").EnumerateArray().Select(count => count.GetInt32()));

        JsonElement postcard = told.GetProperty("postcard");
        Assert.Equal(["A postcard from 0x401000", "Return to sender"], Texts(postcard.GetProperty("titles")));
        Assert.Equal(["GET / 200 OK", "GET /dusk.svg 200 OK", "GET /stamp.svg 200 OK", "GET /style.css 200 OK"], Texts(postcard.GetProperty("log")));
        Assert.Equal("/examples/media/postcard/site/", postcard.GetProperty("back").GetString());

        string chart = told.GetProperty("sprint").GetString()!;
        Assert.StartsWith("data:image/svg+xml,<svg ", chart);
        Assert.Contains(">B&amp;B</text>", chart);

        JsonElement scene = told.GetProperty("scene");
        Assert.Equal(["line 2: f32x4.sqr is no instruction that this page knows", "line 2: f32x4.mul takes 2 values, and the stack has too few",
            "at the end: one value has to be left, and there are 2", "version 2, ready N ms after the change", "version 3, ready N ms after the change"],
            Texts(scene.GetProperty("says")));
        double[] sums = [.. scene.GetProperty("sums").EnumerateArray().Select(sum => sum.GetDouble())];
        Assert.True(sums[0] > 0 && Math.Abs(sums[2] - sums[0]) < 0.2 * sums[0], $"the picture did not go on after a mistake: {string.Join(", ", sums)}");
        Assert.True(sums[3] != sums[4], "new lines did not change the picture");

        string[][] cycles = [.. told.GetProperty("cycles").EnumerateArray().Select(Texts)];
        Assert.Equal(File.ReadLines(Repo.Sample("Cycles", "Page", "instructions.txt")).Where(line => line.Length > 0 && line[0] != '#').Select(line => line.Split('|')[0].Trim()), cycles.Select(row => row[0]));
        Assert.All(cycles, row => Assert.All(row[1..], number => Assert.InRange(double.Parse(number, CultureInfo.InvariantCulture), 0.05, 200)));
        Assert.InRange(double.Parse(cycles[0][1], CultureInfo.InvariantCulture), 0.8, 1.25);         // the clock, measured by itself
        // A compiler that did the clock's 32 additions in one step would not show there. It would here: a multiplication takes
        // about three cycles on every processor of today, and would then seem to take eighty.
        Assert.InRange(double.Parse(cycles.Single(row => row[0] == "i32.mul")[1], CultureInfo.InvariantCulture), 1.5, 10);

        foreach ((JsonElement system, int mistakes) in told.GetProperty("guard").EnumerateArray().Zip([9, 8]))
        {
            string[][] functions = [.. system.EnumerateArray().Select(Texts)];
            Assert.Equal(11, functions.Length);
            Assert.Equal(mistakes, functions.Count(function => function[1] == "CAUGHT"));
            Assert.All(functions, function => Assert.Equal(function[1] == "CAUGHT", function[3].Length > 0 && !function[3].Contains('|') && function[2] != "Keeps every rule here."));
        }

        Assert.Equal("dotnet run silk.cs -- 1.25,1.57,1.07,0.39", told.GetProperty("silk").GetString());
        Assert.True(told.GetProperty("gears").GetBoolean(), "headers.js did not isolate a frame");
    }

    /// <summary>A JSON list of texts.</summary>
    /// <param name="list">The list.</param>
    /// <returns>Its texts.</returns>
    private static string[] Texts(JsonElement list) => [.. list.EnumerateArray().Select(text => text.GetString()!)];

    /// <summary>The bytes that samples/consumers/Rain prints for a picture: its procedure `draw`, once more.</summary>
    /// <param name="picture">"letters" and "light", 34 lines of 120 places each.</param>
    /// <returns>The text for a terminal: a color whenever it changes, and a letter or a space.</returns>
    private static byte[] AsRainPrints(JsonElement picture)
    {
        int[] shades = [235, 22, 23, 29, 35, 41, 48, 84, 157, 231];
        int[] letters = [.. picture.GetProperty("letters").EnumerateArray().Select(letter => letter.GetInt32())], light = [.. picture.GetProperty("light").EnumerateArray().Select(bright => bright.GetInt32())];
        var text = new StringBuilder("\e[H");
        int now = -1;
        for (int place = 0; place < letters.Length; place++)
        {
            if (light[place] != now) text.Append(CultureInfo.InvariantCulture, $"\e[38;5;{shades[now = light[place]]:000}m");
            text.Append(now == 0 ? ' ' : (char)letters[place]);
            if (place % 120 == 119) text.Append('\n');
        }

        return Encoding.ASCII.GetBytes(text.Append("\e[0m").ToString());
    }

    /// <summary>
    /// The folder docs/ on a port of this machine, the way GitHub Pages has it: files with their types, and none of the
    /// headers that some pages would like to have.
    /// </summary>
    /// <remarks>
    /// On plain sockets. HttpListener is easier to write, but on Linux and macOS it dropped up to 14 of 3,000 requests of a
    /// client that breaks off films as a browser does, and it answered nobody for ten seconds while other tests held the
    /// threads of the pool. The figure whose file was missing then stayed a picture. Here every connection has a thread
    /// of its own and one request.
    /// </remarks>
    private sealed class DocsServer : IDisposable
    {
        private static readonly Dictionary<string, string> Types = new()
        {
            [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript", [".mjs"] = "text/javascript", [".wasm"] = "application/wasm", [".css"] = "text/css",
            [".svg"] = "image/svg+xml", [".png"] = "image/png", [".jpg"] = "image/jpeg", [".mp4"] = "video/mp4", [".txt"] = "text/plain; charset=utf-8", [".asm"] = "text/plain; charset=utf-8",
        };

        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Dictionary<string, string> _made;

        /// <summary>Starts it, on a port that the system chooses.</summary>
        /// <param name="made">Pages that are no files, by their path.</param>
        /// <exception cref="SocketException">No port was free.</exception>
        public DocsServer(Dictionary<string, string> made)
        {
            _made = made;
            _listener.Start();
            Address = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/");
            new Thread(Listen) { IsBackground = true, Name = "docs server" }.Start();
        }

        /// <summary>Where it listens.</summary>
        public Uri Address { get; }

        /// <summary>Ends it. Answers that are on their way go on until the browser is gone.</summary>
        public void Dispose() => _listener.Dispose();

        /// <summary>Takes connections until <see cref="Dispose"/>.</summary>
        private void Listen()
        {
            while (true)
            {
                TcpClient client;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException)
                {
                    return;     // Dispose ended the wait
                }

                new Thread(() => Answer(client)) { IsBackground = true, Name = "docs server's answer" }.Start();
            }
        }

        /// <summary>Reads a request and sends the file, or 404. The connection ends with the answer.</summary>
        /// <param name="client">The connection, which this closes.</param>
        private void Answer(TcpClient client)
        {
            using (client)
            {
                try
                {
                    NetworkStream stream = client.GetStream();
                    using var request = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                    if (request.ReadLine() is not { } line) return;         // a browser also opens connections in advance
                    while (request.ReadLine() is { Length: > 0 }) { }       // to its end: unread headers would reset the connection
                    string path = line.Split(' ')[1].Split('?')[0], file = Path.Combine(Repo.Root, "docs", path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                    byte[]? body = _made.TryGetValue(path, out string? text) ? Encoding.UTF8.GetBytes(text) : File.Exists(file) ? File.ReadAllBytes(file) : null;
                    stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 {(body is null ? "404 Not Found" : "200 OK")}\r\nContent-Type: {Types.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream")}\r\n" +
                        $"Content-Length: {body?.Length ?? 0}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"));
                    stream.Write(body ?? []);
                }
                catch (IOException)
                {
                    // The browser went away: it asks for a film, takes the beginning and hangs up.
                }
            }
        }
    }
}
