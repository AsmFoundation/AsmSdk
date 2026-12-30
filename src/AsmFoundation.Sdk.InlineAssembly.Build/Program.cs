// The build step of AsmFoundation.Sdk.InlineAssembly. The package's targets run it in front of the C# compiler:
//
//   dotnet AsmFoundation.Sdk.InlineAssembly.Build.dll --compiler <folder> <file with the settings>
//       reads the project's C# files, makes machine code of the assembly in them, and writes the copies that the compiler gets instead.
//       The folder is the one with the compiler library of the .NET SDK that builds the project (sdk/<version>/Roslyn/bincore).
//
//   dotnet AsmFoundation.Sdk.InlineAssembly.Build.dll --patch <program>
//       puts the assembly into its places in a finished program of NativeAOT, see Finished.cs.
//
// What it prints is worded as MSBuild's own diagnostics, so that errors and warnings appear at their places in the C# files.

using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using AsmFoundation.Sdk.InlineAssembly.Build;

try
{
    if (args is ["--patch", var program])
    {
        Finished.Patch(program);
        return 0;
    }
    if (args is not ["--compiler", var compiler, var settings]) throw new AsmException("AsmFoundation.Sdk.InlineAssembly : error ASM0298: The build step got no file with its settings, which is a mistake of the package and not of the project");
    // Compiled ahead of time in the SDK, which a package's own copy could not be for every machine. And it knows exactly the C# that the compiler
    // behind it will read. It answers for the older version that the analyzer was made with, too.
    AssemblyLoadContext.Default.Resolving += (context, name) => Path.Combine(compiler, name.Name + ".dll") is var file && File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
    Make(settings);
    return 0;
}
catch (AsmException e)
{
    Console.WriteLine(e.Message);
    return 1;
}
catch (Exception e)
{
    // Without this the build would show nothing but an exit code.
    Console.WriteLine($"AsmFoundation.Sdk.InlineAssembly : error ASM0298: The build step has failed, which is a mistake of the package and not of the project: {e.ToString().ReplaceLineEndings(" ")}");
    return 1;
}

// Makes everything that the compiler gets for one project. The two lists at the end tell the targets which files to take out and which to put in.
// A method of its own, never inlined: the JIT needs the compiler library as soon as it compiles this one, and nobody could find that before.
[MethodImpl(MethodImplOptions.NoInlining)]
static void Make(string file)
{
    Settings settings = Settings.Read(file);
    string copies = Directory.CreateDirectory(Path.Combine(settings.Output, "copies")).FullName, image = Path.Combine(settings.Output, "AsmImage.g.cs");
    var rewriter = new SourceRewriter(settings.References, settings.Options, settings.Severities);
    Dictionary<string, string> drafts = rewriter.Read(settings.Files);
    var written = new Dictionary<string, string>();
    var added = new List<string>();
    if (rewriter.Sites.Count > 0)
    {
        Images images = new Assembler(settings.Tools, settings.Output, settings.Severities).Make(rewriter.Sites);
        Save(image, ImageWriter.Write(rewriter.Sites, images));
        // The image first: C# runs what the files have to run at the start of the program in the files' order, and it has to be there before
        // anything of the project's own.
        added.AddRange([image, settings.Inside]);
    }
    foreach ((string path, string text) in rewriter.Write(drafts))
    {
        // The number keeps two files of one name apart.
        string copy = Path.Combine(copies, $"{settings.Files.IndexOf(path)}-{Path.GetFileName(path)}");
        Save(copy, text);
        written[path] = copy;
    }
    // Copies of an earlier build may be of files that have no assembly any more.
    foreach (string old in Directory.GetFiles(copies).Except(written.Values)) File.Delete(old);
    File.WriteAllLines(Path.Combine(settings.Output, "removed.txt"), written.Keys.Select(settings.Name));
    File.WriteAllLines(Path.Combine(settings.Output, "added.txt"), [.. added, .. written.Values]);
    // Every place inside, on every system: the build stops otherwise. Seen with -v:normal.
    if (rewriter.Sites.Count > 0) Console.WriteLine($"AsmFoundation.Sdk.InlineAssembly: {Many(rewriter.Sites.Count, "place")} with assembly in {Many(written.Count, "file")}");

    static string Many(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";
}

// Leaves a file alone that would not change: its new date alone would make MSBuild compile the project again.
static void Save(string path, string text)
{
    if (!File.Exists(path) || File.ReadAllText(path) != text) File.WriteAllText(path, text);
}
