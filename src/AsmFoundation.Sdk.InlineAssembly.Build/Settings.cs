using Microsoft.CodeAnalysis.CSharp;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>What the project tells the build step, from a file that the targets write.</summary>
/// <remarks>
/// A file and not a command line, because a project may have more files than a command line has room for, and because MSBuild can
/// compare a file with the one of the last build: when nothing in it has changed, the step need not run.
/// <para>
/// Each line is a word, a space, and a value: <c>out</c>, <c>tools</c>, <c>inside</c>, <c>language</c>, <c>codepage</c>, <c>strict</c>, <c>movable</c> once, and <c>define</c>, <c>ref</c>, <c>config</c>,
/// <c>error</c>, <c>warning</c>, <c>quiet</c> and <c>file</c> as often as needed. Behind a file's path may come | and the name that the project gave it.
/// </para>
/// </remarks>
internal sealed class Settings
{
    /// <summary>The names that the project gave its files, by their full paths.</summary>
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);

    /// <summary>The folder for everything that is generated.</summary>
    public string Output { get; private set; } = "";
    /// <summary>The folder with the assemblers for this machine.</summary>
    public string Tools { get; private set; } = "";
    /// <summary>The package's source that puts the texts into their places at run time. A project gets it only when it has texts.</summary>
    public string Inside { get; private set; } = "";
    /// <summary>The project's reference assemblies.</summary>
    public List<string> References { get; } = [];
    /// <summary>The project's C# files, by their full paths, each one once.</summary>
    public List<string> Files { get; } = [];
    /// <summary>How the project's C# is read.</summary>
    public CSharpParseOptions Options { get; private set; } = CSharpParseOptions.Default;
    /// <summary>What the project wants to hear about which rule.</summary>
    public Severities Severities { get; private set; } = new(false, [], [], [], []);
    /// <summary>Whether the project wants the same result in every folder. Then no copy may say in which one it was made.</summary>
    public bool Movable { get; private set; }
    /// <summary>Reads the project's C# files with the encoding that the compiler would find for them.</summary>
    public SourceReader Reader { get; private set; } = new(null);

    /// <summary>Reads the file.</summary>
    /// <param name="path">Its path.</param><returns>The settings.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="AsmException">There is a line in it that nobody has written on purpose.</exception>
    public static Settings Read(string path)
    {
        var settings = new Settings();
        var symbols = new List<string>();
        List<string> configs = [], errors = [], warnings = [], quiet = [];
        bool strict = false;
        LanguageVersion language = LanguageVersion.Default;
        // Two spellings of one file are one file wherever the system takes them for one.
        var known = new HashSet<string>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        foreach (string[] line in File.ReadAllLines(path).Where(l => l.Length > 0).Select(l => l.Split(' ', 2)))
        {
            // A property without a value is a line with a word alone.
            string value = line.Length > 1 ? line[1].Trim() : "";
            switch (line[0])
            {
                case "out": settings.Output = value; break;
                case "tools": settings.Tools = value; break;
                case "inside": settings.Inside = value; break;
                // A version that is newer than this program is read as the newest one it knows.
                case "language": language = LanguageVersionFacts.TryParse(value, out LanguageVersion version) ? version : LanguageVersion.Preview; break;
                case "codepage": settings.Reader = new SourceReader(SourceReader.Named(value)); break;
                case "define": if (value.Length > 0) symbols.Add(value); break;
                case "ref": if (File.Exists(value)) settings.References.Add(value); break;
                case "config": if (File.Exists(value)) configs.Add(value); break;
                case "strict": strict = value.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                case "movable": settings.Movable = value.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                case "error": errors.AddRange(Codes(value)); break;
                case "warning": warnings.AddRange(Codes(value)); break;
                case "quiet": quiet.AddRange(Codes(value)); break;
                case "file":
                    string[] parts = value.Split('|');
                    // A project with its package folder inside finds the package's sources twice: once by the package's own word, once by **/*.cs.
                    // The compiler reads such a file once and only warns.
                    if (!known.Add(parts[0])) break;
                    settings.Files.Add(parts[0]);
                    if (parts.Length > 1) settings._names[parts[0]] = parts[1];
                    break;
                default: throw new AsmException($"{path} : error ASM0298: Nobody knows what '{line[0]}' means, which is a mistake of the package and not of the project");
            }
        }
        settings.Options = new CSharpParseOptions(language, preprocessorSymbols: symbols);
        settings.Severities = new Severities(strict, errors, warnings, quiet, configs);
        return settings;

        // MSBuild parts the lists of codes at semicolons, but C# projects may use commas and spaces, too.
        static string[] Codes(string value) => value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>The name by which MSBuild knows a file: an item is taken out by the name that it was put in with.</summary>
    /// <param name="path">A file's full path.</param>
    /// <returns>The project's own name for it; without one it is relative to the project, where this runs.</returns>
    public string Name(string path) => _names.TryGetValue(path, out string? name) ? name : Path.GetRelativePath(Environment.CurrentDirectory, path);
}
