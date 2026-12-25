// The same function with a loop of its own in C#: one socket, no HttpClient.
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
socket.Connect(IPEndPoint.Parse(Environment.GetEnvironmentVariable("AWS_LAMBDA_RUNTIME_API")!));
byte[] inbox = new byte[64 << 10];
int have = 0;

while (true)
{
    Send("GET /2018-06-01/runtime/invocation/next HTTP/1.1\r\nHost: lambda\r\n\r\n"u8);
    (string id, ReadOnlyMemory<byte> body) = Receive();
    Event e = JsonSerializer.Deserialize(body.Span, Json.Default.Event)!;
    byte[] answer = JsonSerializer.SerializeToUtf8Bytes(new Reply(200, new() { ["content-type"] = "image/svg+xml" }, Chart.Svg(e.RawQueryString ?? "")), Json.Default.Reply);
    Send([.. Encoding.ASCII.GetBytes($"POST /2018-06-01/runtime/invocation/{id}/response HTTP/1.1\r\nHost: lambda\r\nContent-Length: {answer.Length}\r\n\r\n"), .. answer]);
    Receive();
}

// Sends all of it, however little the socket takes at a time.
void Send(ReadOnlySpan<byte> bytes)
{
    while (bytes.Length > 0) bytes = bytes[socket.Send(bytes)..];
}

// One HTTP message: its request id, when it has one, and its body, plain or in chunks.
(string Id, ReadOnlyMemory<byte> Body) Receive()
{
    have = 0;
    int end;
    while ((end = inbox.AsSpan(0, have).IndexOf("\r\n\r\n"u8)) < 0) More();
    string id = "";
    int length = 0;
    bool chunked = false;
    foreach (string line in Encoding.ASCII.GetString(inbox, 0, end).Split("\r\n"))
    {
        if (line.StartsWith("Lambda-Runtime-Aws-Request-Id: ", StringComparison.OrdinalIgnoreCase)) id = line[31..];
        else if (line.StartsWith("Content-Length: ", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line.AsSpan(16));
        else if (line.StartsWith("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase)) chunked = true;
    }

    int start = end + 4;
    if (!chunked)
    {
        while (have < start + length) More();
        return (id, inbox.AsMemory(start, length));
    }

    int at = start;
    length = 0;
    while (true)
    {
        int feed;
        while ((feed = inbox.AsSpan(at, have - at).IndexOf("\r\n"u8)) < 0) More();
        int size = int.Parse(Encoding.ASCII.GetString(inbox, at, feed), System.Globalization.NumberStyles.HexNumber);
        at += feed + 2;
        while (have < at + size + 2) More();
        inbox.AsSpan(at, size).CopyTo(inbox.AsSpan(start + length));
        length += size;
        at += size + 2;
        if (size == 0) return (id, inbox.AsMemory(start, length));
    }
}

// Waits for more bytes from AWS, and makes room for them. The connection's end is the program's end.
void More()
{
    if (have == inbox.Length) Array.Resize(ref inbox, inbox.Length * 2);
    int n = socket.Receive(inbox.AsSpan(have));
    if (n == 0) Environment.Exit(1);
    have += n;
}

/// <summary>The one part of the event this function reads.</summary>
/// <param name="RawQueryString">What stands after the "?" of the link, still encoded; null without one.</param>
record Event(string? RawQueryString);

/// <summary>What Lambda turns into an HTTP answer.</summary>
/// <param name="StatusCode">200 when all is well.</param>
/// <param name="Headers">The answer's headers.</param>
/// <param name="Body">Its text.</param>
record Reply(int StatusCode, Dictionary<string, string> Headers, string Body);

/// <summary>JSON code written while the project is compiled: Native AOT has no reflection to fall back on.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Event)), JsonSerializable(typeof(Reply))]
partial class Json : JsonSerializerContext;
