// pack.cs - puts www/ into the program: every file compressed, its HTTP answer in front of it.
//
//   dotnet run --file pack.cs -- <the pages' folder> <the folder to write>
//
// Postcard.asmproj runs it before the assembler. It writes one N.http per file, the bytes that will
// travel to the browser, and site.inc, which places them in the program with a table of paths. The
// table holds distances from its own start instead of addresses, so nothing has to be fixed up
// when the program is loaded.
using System.IO.Compression;
using System.Text;

if (args is not [string www, string output])
{
    Console.Error.WriteLine("usage: pack.cs <the pages' folder> <the folder to write>");
    return 2;
}

var types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    [".html"] = "text/html; charset=utf-8", [".css"] = "text/css; charset=utf-8", [".js"] = "text/javascript; charset=utf-8",
    [".svg"] = "image/svg+xml", [".txt"] = "text/plain; charset=utf-8", [".json"] = "application/json",
    [".png"] = "image/png", [".jpg"] = "image/jpeg", [".webp"] = "image/webp", [".ico"] = "image/x-icon", [".woff2"] = "font/woff2",
};

Directory.CreateDirectory(output);
var data = new StringBuilder();
var table = new StringBuilder();
int count = 0, raw = 0, packed = 0;

// Sorted by name, so that the same pages always make the same program.
string[] files = [.. Directory.GetFiles(www, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
foreach (string file in files.Where(f => Path.GetFileName(f) != "404.html"))
{
    string path = "/" + Path.GetRelativePath(www, file).Replace('\\', '/');
    if (!types.TryGetValue(Path.GetExtension(file), out string? type))
    {
        Console.Error.WriteLine($"{file} : error PACK001: no content type is known for {Path.GetExtension(file)}; add it to pack.cs");
        return 1;
    }

    // index.html answers for its folder: a visitor asks for "/", never for "/index.html".
    Add(Path.GetFileName(file) == "index.html" ? path[..^"index.html".Length] : path, "200 OK", type, File.ReadAllBytes(file));
}

int routes = count;
string missing = Path.Combine(www, "404.html");
Add("", "404 Not Found", types[".html"], File.Exists(missing) ? File.ReadAllBytes(missing) : "Not found"u8.ToArray());
Add("", "405 Method Not Allowed\r\nAllow: GET, HEAD\r\nConnection: close", types[".txt"], "This page can only be read.\n"u8.ToArray());

File.WriteAllText(Path.Combine(output, "site.inc"), $"""
    ; site.inc - written by pack.cs from www/; edits here are lost at the next build.

    struc ROUTE                             ; one file; places are distances from `routes`
        .path           resd 1
        .path_length    resd 1
        .answer         resd 1
        .answer_length  resd 1
        .head_length    resd 1              ; the answer's part before the file: all that HEAD gets
    endstruc
    route_count equ {routes}
    ROUTES      equ 0
    NOT_FOUND   equ ROUTE_size * {routes}
    NOT_ALLOWED equ ROUTE_size * {routes + 1}

    section .rodata
    align 4
    routes:
    {table}
    {data}
    """.ReplaceLineEndings("\n"));
Console.WriteLine($"pack.cs: {routes + 1} files, {raw:N0} bytes, {packed:N0} as ready answers");
return 0;

// Writes one answer to its own file and its row to the table.
void Add(string path, string status, string type, byte[] body)
{
    using var small = new MemoryStream();
    using (var gzip = new GZipStream(small, CompressionLevel.SmallestSize, leaveOpen: true)) gzip.Write(body);
    byte[] head = Encoding.ASCII.GetBytes(
        $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Encoding: gzip\r\nContent-Length: {small.Length}\r\n\r\n");
    string name = Path.Combine(output, $"{count}.http").Replace('\\', '/');
    File.WriteAllBytes(name, [.. head, .. small.ToArray()]);

    // A quote or a percent sign in a file's name would end the string or start a macro.
    string bytes = path.Length == 0 ? "db 0" : "db " + string.Join(", ", Encoding.UTF8.GetBytes(Uri.EscapeDataString(path).Replace("%2F", "/")));
    data.Append($"path_{count}: {bytes}\nanswer_{count}: incbin \"{name}\"\nanswer_{count}_end:\n");
    table.Append($"    dd path_{count} - routes, answer_{count} - path_{count}{(path.Length == 0 ? " - 1" : "")}, answer_{count} - routes, answer_{count}_end - answer_{count}, {head.Length}    ; {(path.Length == 0 ? status[..3] : path)}\n");
    raw += body.Length;
    packed += head.Length + (int)small.Length;
    count++;
}
