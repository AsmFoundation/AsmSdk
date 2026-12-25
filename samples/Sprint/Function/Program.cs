// A cloud function in C#. The loop that talks to AWS Lambda is assembly, linked into the same file.
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

if (Environment.GetEnvironmentVariable("AWS_LAMBDA_RUNTIME_API") is not { } api)
{
    Console.Error.WriteLine("bootstrap: AWS Lambda starts this program, or its emulator does");
    return 1;
}

unsafe
{
    return Lambda.Runtime.LambdaRun(api, &Answer);

    // Assembly calls this once for each request: the event's bytes in, the answer's bytes out. Returns how many
    // bytes the answer has, or minus the length of an error.
    [UnmanagedCallersOnly]
    static int Answer(byte* request, int length, byte* reply, int room)
    {
        try
        {
            Event e = JsonSerializer.Deserialize(new ReadOnlySpan<byte>(request, length), Json.Default.Event)!;
            var answer = new Reply(200, new() { ["content-type"] = "image/svg+xml" }, Chart.Svg(e.RawQueryString ?? ""));
            return Put(JsonSerializer.SerializeToUtf8Bytes(answer, Json.Default.Reply));
        }
        catch (Exception e)     // no exception may cross into assembly: Lambda hears about it instead
        {
            return -Put(JsonSerializer.SerializeToUtf8Bytes(new Error(e.GetType().Name, e.Message), Json.Default.Error));
        }

        int Put(byte[] bytes)
        {
            bytes.CopyTo(new Span<byte>(reply, room));
            return bytes.Length;
        }
    }
}

/// <summary>The one part of the event that this function reads.</summary>
/// <param name="RawQueryString">What stands after the "?" of the link, still encoded. Null without one.</param>
record Event(string? RawQueryString);

/// <summary>What Lambda turns into an HTTP answer.</summary>
/// <param name="StatusCode">200 when all is well.</param>
/// <param name="Headers">The answer's headers.</param>
/// <param name="Body">Its text.</param>
record Reply(int StatusCode, Dictionary<string, string> Headers, string Body);

/// <summary>What Lambda shows when a function fails.</summary>
/// <param name="ErrorType">The exception's type.</param>
/// <param name="ErrorMessage">Its message, which ends up in the log and with the caller.</param>
record Error(string ErrorType, string ErrorMessage);

/// <summary>JSON code that is written while the project is compiled: Native AOT has no reflection to fall back on.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Event)), JsonSerializable(typeof(Reply)), JsonSerializable(typeof(Error))]
partial class Json : JsonSerializerContext;
