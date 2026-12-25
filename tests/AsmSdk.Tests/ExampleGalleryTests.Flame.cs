using System.Text.Json;
using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

// samples/Flame: a .NET profiler in assembly, run by the sample's own flame.cs, as its page tells a reader to.
public sealed partial class ExampleGalleryTests
{
    /// <summary>One call as flame.cs drew it.</summary>
    /// <param name="Name">The method, as a person would write it.</param>
    /// <param name="Depth">How many calls it sits in, 0 for the outermost.</param>
    /// <param name="Start">When it began, in nanoseconds.</param>
    /// <param name="Length">How long it took, in nanoseconds.</param>
    private readonly record struct WatchedCall(string Name, int Depth, int Start, int Length);

    /// <summary>Runs flame.cs, which builds the profiler, runs a program under it and draws one piece of its work.</summary>
    /// <param name="arguments">What the page's command has after "flame.cs": the program, the method, an address.</param>
    /// <returns>The run, and the calls it drew, each before the calls it made.</returns>
    private (CommandResult Run, List<WatchedCall> Calls) RunFlame(params string[] arguments)
    {
        string folder = Directory.CreateDirectory(Path.Combine(RunFolder, "flame")).FullName, page = Path.Combine(folder, "flame.html");
        File.Delete(page);
        // --no-cache: the CLI remembers a file it has built, and does not know that the SDK was repacked.
        CommandResult run = sdk.DotnetCommandIn(folder, ["run", "--no-cache", "--file", Repo.Sample("Flame", "flame.cs"), "--", .. arguments]);
        Assert.True(run.ExitCode == 0, run.Tail());
        Assert.False(File.Exists(Path.Combine(folder, "app.flame")), "the notes, 150 MB, were left behind");
        string data = Regex.Match(File.ReadAllText(page), @"querySelector\(""#flame""\), (\{.*\})\);</script>", RegexOptions.Singleline).Groups[1].Value;
        using JsonDocument json = JsonDocument.Parse(data);     // "<\/", which keeps the page's script whole, is "</" in JSON too
        string[] names = [.. json.RootElement.GetProperty("names").EnumerateArray().Select(name => name.GetString()!)];
        int[][] calls = [.. json.RootElement.GetProperty("calls").EnumerateArray().Select(number => number.GetInt32()).Chunk(4)];
        return (run, [.. calls.Select(call => new WatchedCall(names[call[0]], call[1], call[2], call[3]))]);
    }

    /// <summary>The names of the calls that a call sits in, the nearest first.</summary>
    /// <param name="calls">All calls.</param>
    /// <param name="index">The call's place among them.</param>
    private static IEnumerable<string> Around(List<WatchedCall> calls, int index)
    {
        for (int at = index, depth = calls[index].Depth; at >= 0 && depth > 0; at--)
        {
            if (calls[at].Depth >= depth) continue;
            depth = calls[at].Depth;
            yield return calls[at].Name;
        }
    }

    /// <summary>
    /// A program whose calls are known in advance (FlameCheck): as many as arithmetic says, the same open calls
    /// as .NET's own StackTrace lists, and the right depth again after an exception that ended several calls
    /// at once. The program starts another one, which inherits the profiler's variables and may not
    /// spoil the notes.
    /// </summary>
    [Fact]
    public void Flame_notes_every_call_of_a_program_whose_calls_are_known()
    {
        NeedX64Dotnet("Flame");
        CommandResult build = sdk.Once("build FlameCheck", () => sdk.Dotnet("build", "tests/projects/FlameCheck/FlameCheck.csproj", "-c", "Release"));
        Assert.True(build.ExitCode == 0, build.Tail());
        string program = Repo.TestProjectPath("FlameCheck", "bin", "Release", "net10.0", "FlameCheck.dll");
        (CommandResult run, List<WatchedCall> calls) = RunFlame(program, "Tree.Fib");
        Assert.Contains("fib 6765", run.StdOut);
        Assert.Contains("child 0", run.StdOut);
        Assert.Equal([21_891, 11, 4, 3, 3, 2], new[] { "Tree.Fib", "Tree.Nest", "Tree.Throws", "Tree.Cleans", "Tree.Cleanup", "Tree.After" }.Select(name => calls.Count(call => call.Name == name)));

        // .NET 11 calls Main from a method that it leaves out of its own list; the notes have it.
        string listed = Regex.Match(run.StdOut, "^stack (.*?)\r?$", RegexOptions.Multiline).Groups[1].Value.Replace("<Main>$", "Main");
        int asked = calls.FindIndex(call => call.Name == "System.Diagnostics.StackTrace..ctor");
        Assert.Equal(listed, string.Join(" < ", Around(calls, asked).Where(name => name != "System.Environment.CallEntryPoint")));

        // After an exception the next call sits where it belongs, and not inside the calls that are over.
        int main = calls.First(call => call.Name == "Tree.Nest").Depth;
        Assert.All(calls.Where(call => call.Name == "Tree.After"), call => Assert.Equal(main, call.Depth));
        Assert.Equal([main + 3, main + 2, main + 1], calls.Where(call => call.Name == "Tree.Cleanup").Select(call => call.Depth));

        // Every call lies inside the one that made it. A nanosecond is lost where a time was rounded.
        var open = new Stack<WatchedCall>();
        foreach (WatchedCall call in calls)
        {
            while (open.Count > call.Depth) open.Pop();
            if (open.TryPeek(out WatchedCall outer)) Assert.True(call.Start >= outer.Start && call.Start + call.Length <= outer.Start + outer.Length + 1, $"{call} is not inside {outer}");
            open.Push(call);
        }

        // Four threads made a thousand calls each at the same time: one thread's work has its own thousand.
        (_, calls) = RunFlame(program, "Tree.OnThread");
        Assert.Equal(1000, calls.Count(call => call.Name == "Tree.OnThread"));
    }

    /// <summary>
    /// The page's own command: flame.cs builds the web application, asks it for a page 5,000 times and draws the
    /// last request. In the very first request, which has not been optimized, every call of the
    /// application's own methods is there, and the prices are worked out inside the JSON serializer, as the
    /// page says.
    /// </summary>
    [Fact]
    public void Flame_draws_one_request_of_a_web_application()
    {
        RequireSamples();
        NeedX64Dotnet("Flame");
        Assert.Contains("\ncd Flame\ndotnet run flame.cs\n", File.ReadAllText(Path.Combine(Repo.Root, "docs", "examples", "flame.md")).ReplaceLineEndings("\n"));
        (CommandResult run, List<WatchedCall> calls) = RunFlame();
        Assert.Matches("asked for /search/tea 5.000 times: \\[{\"name\":\"Black Tea\",\"price\":10.16,\"available\":true}", run.StdOut);
        Assert.Contains(calls, call => call.Name == "Catalog.Search");
        Assert.InRange(calls.Count, 20, 20_000);

        (run, calls) = RunFlame("--first");
        Assert.Contains("once: [{\"name\":\"Black Tea\"", run.StdOut);
        Assert.Equal([48, 5], new[] { "Catalog.Score", "Prices.For" }.Select(name => calls.Count(call => call.Name == name)));
        Assert.All(Enumerable.Range(0, calls.Count).Where(i => calls[i].Name == "Prices.For"), i =>
            Assert.Contains(Around(calls, i), name => name.StartsWith("System.Text.Json.", StringComparison.Ordinal)));
        Assert.True(calls.Count > 100_000, $"only {calls.Count:N0} calls");
    }
}
