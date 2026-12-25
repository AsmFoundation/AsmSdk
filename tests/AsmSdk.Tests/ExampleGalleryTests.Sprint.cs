using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

// samples/Sprint: a function for AWS Lambda in assembly, and one in C# with the same assembly inside.
public sealed partial class ExampleGalleryTests
{
    /// <summary>Sprint's assembly function as the samples' build leaves it.</summary>
    private static readonly string Bars = Repo.Sample("Sprint", "Bars", "bin", "Release", "freestanding", "linux-x64", "bootstrap");

    /// <summary>
    /// The page's publish command, on every build machine: it ends with a zip that holds the program under
    /// the name AWS looks for, marked as a file that Linux may run. Windows has no such mark, so the zip has
    /// to say that it was made elsewhere.
    /// </summary>
    [Fact]
    public void Sprint_publishes_the_zip_that_aws_wants()
    {
        RequireSamples();
        string folder = CopySample("Sprint", "sprint");
        string page = File.ReadAllText(Path.Combine(Repo.Root, "docs", "examples", "sprint.md"));
        string command = Regex.Match(page, "^dotnet (publish .+)$", RegexOptions.Multiline).Groups[1].Value.TrimEnd();
        Assert.Equal("publish Sprint/Bars", command);
        CommandResult publish = sdk.DotnetIn(Path.GetDirectoryName(folder)!, command.Split(' '));
        Assert.True(publish.ExitCode == 0, publish.Tail());

        string file = Path.Combine(folder, "Bars", "function.zip");
        byte[] program = File.ReadAllBytes(Path.Combine(folder, "Bars", "bin", "Release", "freestanding", "linux-x64", "publish", "bootstrap"));
        Assert.True(program.Length < 4096, $"the function is {program.Length} bytes");
        using (ZipArchive zip = ZipFile.OpenRead(file))
        {
            ZipArchiveEntry entry = Assert.Single(zip.Entries);
            Assert.Equal("bootstrap", entry.FullName);
            Assert.Equal(0b1_000_000_111_101_101, entry.ExternalAttributes >>> 16);     // a file, rwxr-xr-x
            using Stream content = entry.Open();
            using var unpacked = new MemoryStream();
            content.CopyTo(unpacked);
            Assert.Equal(program, unpacked.ToArray());
        }

        byte[] bytes = File.ReadAllBytes(file);
        Assert.Equal(3, bytes[bytes.AsSpan().LastIndexOf("PK\u0001\u0002"u8) + 5]);     // made on Unix, which is what makes those rights count
    }

    /// <summary>
    /// 400 random links, and the assembly function draws the picture that the C# one's code draws, character for
    /// character. The events come in one piece or in chunks of random size. An event that is too long for
    /// it is answered with an error, and the next one is served again.
    /// </summary>
    [Fact]
    public void Sprint_draws_the_same_pictures_as_csharp()
    {
        RequireSamples();
        NeedLinuxX64();
        using var cloud = new LambdaService(Bars);
        Compare(cloud, 400);
        (bool good, string error) = cloud.Ask(JsonSerializer.SerializeToUtf8Bytes(new { filler = new string('y', 64 << 10), rawQueryString = "a=1" }));
        Assert.False(good);
        Assert.Contains("\"errorType\":\"TooLong\"", error);
        Compare(cloud, 3);
    }

    /// <summary>
    /// C# and assembly in one executable: the C# function, compiled with Native AOT on this machine with the
    /// assembly library linked in, draws the same pictures. It gets an event of 5.9 MB whole, and an
    /// exception in its C# part reaches Lambda as an error.
    /// </summary>
    [Fact]
    public void Sprint_library_is_part_of_a_csharp_function()
    {
        RequireSamples();
        NeedLinuxX64();
        string folder = CopySample("Sprint", "sprint-csharp");
        CommandResult publish = sdk.DotnetIn(Path.GetDirectoryName(folder)!, ["publish", "Sprint/Function"]);
        NativeLayoutTests.SkipWithoutNativeAotLinker(publish);
        Assert.True(publish.ExitCode == 0, publish.Tail());
        string program = Path.Combine(folder, "Function", "bin", "Release", "net10.0", "linux-x64", "publish", "bootstrap");
        Assert.True(File.Exists(Path.Combine(folder, "Function", "function.zip")), publish.Tail());

        using var cloud = new LambdaService(program);
        Compare(cloud, 100);
        (bool good, string answer) = cloud.Ask(JsonSerializer.SerializeToUtf8Bytes(new { filler = new string('y', 5_900_000), rawQueryString = "a=1" }), chunk: 50_000);
        Assert.True(good, answer);
        Assert.Equal(Chart.Svg("a=1"), Picture(answer));
        (good, string error) = cloud.Ask("this is not JSON"u8.ToArray());
        Assert.False(good);
        Assert.Contains("\"errorType\":\"JsonException\"", error);
        Compare(cloud, 3);
    }

    /// <summary>Started by hand, the function says who should start it.</summary>
    [Fact]
    public void Sprint_says_who_starts_it()
    {
        RequireSamples();
        if (LinuxRunner.ExecutableMode == "none") Assert.Skip("No Linux to run the function on");
        CommandResult run = LinuxRunner.RunExecutable(Bars);
        Assert.Equal(1, run.ExitCode);
        Assert.Contains("bootstrap: AWS Lambda starts this program", run.Output);
    }

    /// <summary>Skips the calling test where a Linux x64 program cannot reach this one: in WSL, it could not.</summary>
    private static void NeedLinuxX64()
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) Assert.Skip("The function is a Linux x64 program that calls this test back");
    }

    /// <summary>Sends random links and compares the pictures with the ones that samples/Sprint/Function/Chart.cs draws here.</summary>
    /// <param name="cloud">The function, and what plays AWS for it.</param>
    /// <param name="count">How many links.</param>
    private static void Compare(LambdaService cloud, int count)
    {
        const string Letters = "abc XYZ<>&\"'\\/%+=?#;äéß漢🙂.,-_09";
        var random = new Random(count);
        Rune[] runes = [.. Letters.EnumerateRunes()];
        for (int i = 0; i < count; i++)
        {
            var bars = new List<string>();
            for (int left = random.Next(20); left > 0; left--)
            {
                string name = string.Concat(Enumerable.Range(0, random.Next(1, 14)).Select(_ => runes[random.Next(runes.Length)].ToString())), value = random.Next((int)Math.Pow(10, random.Next(1, 7))).ToString(CultureInfo.InvariantCulture);
                if (random.Next(2) == 0) value += "." + random.Next(1000);
                name = Uri.EscapeDataString(name);
                bars.Add($"{(random.Next(10) == 0 ? name : name.Replace("%20", "+"))}={value}");
                if (random.Next(20) == 0) bars.Add("a-name-without-a-value");
            }

            string link = string.Join('&', bars);
            // JSON may write the "&" of the link as it is, or as \u0026.
            var style = new JsonSerializerOptions { Encoder = random.Next(3) == 0 ? JavaScriptEncoder.Default : JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            byte[] request = JsonSerializer.SerializeToUtf8Bytes(new { version = "2.0", headers = new { filler = new string('y', random.Next(3) * 1500) }, rawQueryString = link, isBase64Encoded = false }, style);
            (bool good, string answer) = cloud.Ask(request, random.Next(2) == 0 ? 0 : random.Next(1, 700));
            Assert.True(good, answer);
            Assert.Equal(Chart.Svg(link), Picture(answer));
        }
    }

    /// <summary>The picture in an answer, which has to be a good one.</summary>
    /// <param name="answer">The answer's JSON.</param>
    private static string Picture(string answer)
    {
        using JsonDocument json = JsonDocument.Parse(answer);
        Assert.Equal(200, json.RootElement.GetProperty("statusCode").GetInt32());
        Assert.Equal("image/svg+xml", json.RootElement.GetProperty("headers").GetProperty("content-type").GetString());
        return json.RootElement.GetProperty("body").GetString()!;
    }

    /// <summary>
    /// AWS Lambda's side of the conversation: starts a function, gives it the address of this small web server,
    /// and hands it an event whenever it asks for one. Disposing ends the function.
    /// </summary>
    private sealed class LambdaService : IDisposable
    {
        private readonly TcpListener _door = new(IPAddress.Loopback, 0);
        private readonly Conversation _function;
        private readonly TcpClient _line;
        private readonly byte[] _heard = new byte[1 << 20];
        private int _have, _asked;

        /// <summary>Starts the function and waits until it connects.</summary>
        /// <param name="program">The function, a Linux program.</param>
        /// <exception cref="TimeoutException">It did not connect within twenty seconds.</exception>
        public LambdaService(string program)
        {
            _door.Start();
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(program, File.GetUnixFileMode(program) | UnixFileMode.UserExecute);
            _function = new Conversation(program, [], new Dictionary<string, string?> { ["AWS_LAMBDA_RUNTIME_API"] = _door.LocalEndpoint.ToString() });
            _line = _door.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
            _line.NoDelay = true;
            _line.ReceiveTimeout = 20_000;
        }

        /// <summary>Hands over one event and waits for what the function makes of it.</summary>
        /// <param name="request">The event's bytes.</param>
        /// <param name="chunk">0 to send it in one piece, or the size of the chunks to send it in.</param>
        /// <returns>Whether the function reported success, and the JSON it sent.</returns>
        public (bool Good, string Body) Ask(byte[] request, int chunk = 0)
        {
            Assert.Equal("GET /2018-06-01/runtime/invocation/next HTTP/1.1", Hear().Line);
            string id = new Guid(++_asked, 0, 0x4000, 0x80, 0, 0, 0, 0, 0, 0, 1).ToString();
            string head = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nLambda-Runtime-Aws-Request-Id: {id}\r\n";
            NetworkStream stream = _line.GetStream();
            if (chunk == 0)
            {
                stream.Write([.. Encoding.ASCII.GetBytes($"{head}Content-Length: {request.Length}\r\n\r\n"), .. request]);
            }
            else
            {
                stream.Write(Encoding.ASCII.GetBytes($"{head}Transfer-Encoding: chunked\r\n\r\n"));
                foreach (byte[] piece in request.Chunk(chunk)) stream.Write([.. Encoding.ASCII.GetBytes($"{piece.Length:x}\r\n"), .. piece, .. "\r\n"u8]);
                stream.Write("0\r\n\r\n"u8);
            }

            (string line, string body) = Hear();
            stream.Write("HTTP/1.1 202 Accepted\r\nContent-Length: 16\r\n\r\n{\"status\":\"OK\"}\n"u8);
            bool good = line == $"POST /2018-06-01/runtime/invocation/{id}/response HTTP/1.1";
            Assert.True(good || line == $"POST /2018-06-01/runtime/invocation/{id}/error HTTP/1.1", line);
            return (good, body);
        }

        /// <summary>Ends the function and closes the door.</summary>
        public void Dispose()
        {
            _function.Dispose();
            _line.Dispose();
            _door.Dispose();
        }

        /// <summary>Reads one request of the function's.</summary>
        /// <returns>Its first line and its body.</returns>
        private (string Line, string Body) Hear()
        {
            int end;
            while ((end = _heard.AsSpan(0, _have).IndexOf("\r\n\r\n"u8)) < 0) More();
            string head = Encoding.ASCII.GetString(_heard, 0, end);
            Match length = Regex.Match(head, "^Content-Length: (\\d+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            int start = end + 4, all = start + (length.Success ? int.Parse(length.Groups[1].Value, CultureInfo.InvariantCulture) : 0);
            while (_have < all) More();
            string body = Encoding.UTF8.GetString(_heard, start, all - start);
            _heard.AsSpan(all, _have - all).CopyTo(_heard);
            _have -= all;
            return (head.Split("\r\n")[0], body);
        }

        private void More()
        {
            int read = _line.GetStream().Read(_heard, _have, _heard.Length - _have);
            Assert.True(read > 0, $"the function hung up: {_function.Said}");
            _have += read;
        }
    }
}
