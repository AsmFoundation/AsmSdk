// zip.cs - puts one file into a zip as a program called "bootstrap", the way AWS Lambda wants it.
//
//   dotnet run --file zip.cs -- <program> <zip>
using System.IO.Compression;

using (var zip = new ZipArchive(File.Create(args[1]), ZipArchiveMode.Create))
{
    ZipArchiveEntry entry = zip.CreateEntry("bootstrap", CompressionLevel.SmallestSize);
    entry.ExternalAttributes = 0b1_000_000_111_101_101 << 16;       // a file, rwxr-xr-x
    entry.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);       // the same program, the same zip
    using Stream into = entry.Open();
    into.Write(File.ReadAllBytes(args[0]));
}

// On Windows .NET marks the zip as made on Windows, and then nobody reads those rights. Say Unix instead.
byte[] bytes = File.ReadAllBytes(args[1]);
int directory = bytes.AsSpan().LastIndexOf("PK\u0001\u0002"u8);
bytes[directory + 5] = 3;
File.WriteAllBytes(args[1], bytes);
Console.WriteLine($"{args[1]}: {bytes.Length:N0} bytes, with a program of {new FileInfo(args[0]).Length:N0} bytes");
