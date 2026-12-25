using System.Globalization;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

// samples/Turbo: functions that take the places of FFmpeg's own in a web page. The builds of FFmpeg are not in this
// repository. The sample's tools get them from npm's CDN, once, and check their SHA-256.
public sealed partial class ExampleGalleryTests
{
    /// <summary>The module that the samples' build made.</summary>
    private static string TurboModule => Repo.Sample("Turbo", "bin", "Release", "freestanding", "browser-wasm", "turbo.wasm");

    /// <summary>
    /// The module lives in the memory of a program that runs already. So it may import that memory and
    /// nothing else, and it may not have data of its own: a data section would be written over FFmpeg's.
    /// The page's numbers, 84 functions and 50 KB, are the module's.
    /// </summary>
    [Fact]
    public void Turbo_brings_functions_and_nothing_else()
    {
        RequireSamples();
        WasmBinary module = WasmBinary.Read(TurboModule);
        Assert.Equal([new WasmEntry("env", "memory", "memory")], module.Imports);
        Assert.All(module.Exports, export => Assert.Equal("function", export.Kind));
        Assert.DoesNotContain(11, module.SectionIds);                   // 11: data
        string page = File.ReadAllText(Path.Combine(Repo.Root, "docs", "examples", "turbo.md")).ReplaceLineEndings(" ");
        string size = (new FileInfo(TurboModule).Length / 1000.0).ToString("0", CultureInfo.InvariantCulture);
        Assert.Contains($"adds {module.Exports.Count} functions, written by hand, in one file of {size} KB", page, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every function against the one of FFmpeg that it replaces, in each build that places.js knows: the
    /// same results, and the same bytes in memory around them (tools/check.mjs). A place that has moved, or
    /// a build that somebody replaced on the CDN, fails here too.
    /// </summary>
    [Fact]
    public void Turbo_answers_as_FFmpeg_does()
    {
        RequireSamples();
        NeedNodeForTurbo();
        CommandResult run = Command.Run("node", ["tools/check.mjs"], Repo.Sample("Turbo"));
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Equal(
            [
                "ffmpeg.wasm 0.13.0: 84 of 84 functions gave the same answer in all of 900 calls",
                "ffmpeg.wasm 0.12.10: 84 of 84 functions gave the same answer in all of 900 calls",
                "libav.js 6.11.9, vp8-opus-avf: 7 of 7 functions gave the same answer in all of 900 calls",
                "libav.js 6.11.9, vp9-opus-avf: 9 of 9 functions gave the same answer in all of 900 calls",
            ],
            run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// The page's own command, on a second of the film: FFmpeg writes the same file with Turbo as without,
    /// byte for byte. How much faster it is depends on the machine and is not checked.
    /// </summary>
    /// <param name="version">The version of ffmpeg.wasm.</param>
    [Theory]
    [InlineData("0.13.0")]
    [InlineData("0.12.10")]
    public void Turbo_writes_the_same_film(string version)
    {
        RequireSamples();
        NeedNodeForTurbo();
        // race.mjs writes out.mp4 into the current folder, so each version gets one of its own.
        string folder = Directory.CreateDirectory(Path.Combine(RunFolder, "turbo-" + version)).FullName;
        CommandResult run = Command.Run("node", [Repo.Sample("Turbo", "race.mjs"), Repo.Sample("Clear", "dive.mp4"), "--core", version, "-t", "1", "-vf", "scale=320:-2"], folder);
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("Both wrote the same file, byte for byte: out.mp4", run.StdOut, StringComparison.Ordinal);
        Assert.Equal("ftyp"u8, File.ReadAllBytes(Path.Combine(folder, "out.mp4")).AsSpan(4, 4));
    }

    /// <summary>
    /// Two builds that start at the same time get Turbo's functions each: turbo.js catches a module on its
    /// way through the browser, and once caught the first one for both. And turbo.wasm may come from a server
    /// that does not call it application/wasm.
    /// </summary>
    [Fact]
    public void Turbo_gets_into_every_core_that_starts()
    {
        RequireSamples();
        NeedNodeForTurbo();
        string Address(params string[] path) => new Uri(Repo.Sample(["Turbo", .. path])).AbsoluteUri;
        string script = $$"""
            import { load } from "{{Address("tools", "builds.mjs")}}";
            import { open, turbo } from "{{Address("turbo.js")}}";
            const create = await load("ffmpeg.wasm 0.13.0");
            const both = await Promise.all([open(create), open(create)]);
            const core = await turbo(create, "data:text/plain;base64,{{Convert.ToBase64String(File.ReadAllBytes(TurboModule))}}")();
            console.log(new Set(both.map((one) => one.memory)).size, "memories,", core.turbo, "functions");
            process.exit(0);
            """;
        // Through a file: the module in it is longer than a command line may be on Windows.
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(RunFolder, "turbo-cores")).FullName, "cores.mjs");
        File.WriteAllText(file, script);
        CommandResult run = Command.Run("node", [file]);
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Equal("2 memories, 84 functions", run.StdOut.Trim());
    }

    /// <summary>
    /// The race on the documentation's page runs copies of the sample's files. They have to be the sample's
    /// present ones, and the module the one that this build made.
    /// </summary>
    [Fact]
    public void Turbo_on_the_docs_site_is_the_sample()
    {
        RequireSamples();
        foreach (string source in new[] { Repo.Sample("Turbo", "turbo.js"), Repo.Sample("Turbo", "places.js"), TurboModule, Repo.Sample("Clear", "dive.mp4") })
        {
            string served = Path.Combine(Repo.Root, "docs", "examples", "media", "turbo", Path.GetFileName(source));
            Assert.True(File.Exists(served) && File.ReadAllBytes(source).AsSpan().SequenceEqual(File.ReadAllBytes(served)),
                $"{Repo.Relative(served)} is not the sample's: copy {Repo.Relative(source)} there");
        }
    }

    /// <summary>Skips the calling test when Node is not on PATH.</summary>
    /// <exception cref="Exception">Xunit's skip exception.</exception>
    private static void NeedNodeForTurbo()
    {
        if (!Command.OnPath("node"))
        {
            Assert.Skip("No Node on PATH to run ffmpeg.wasm here");
        }
    }
}
