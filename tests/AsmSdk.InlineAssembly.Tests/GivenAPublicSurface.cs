using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>
/// Every name of the package that a project can use or meet: the words and their types, the properties, items and targets of its build, its codes. All
/// of them are in Surface.Shipped.txt, and a name that comes, goes or changes fails here until that file says so too.
/// </summary>
/// <remarks>
/// The SDK has the same for its own names (GivenThatWeHaveAPublicSurface). A change is allowed, but never by accident: with <c>ASMSDK_TEST_ACCEPT=1</c>
/// the test writes the file, and its difference goes into the commit with the entry in the CHANGELOG that explains it.
/// </remarks>
public sealed partial class GivenAPublicSurface
{
    /// <summary>The first line of the list, which says what it is.</summary>
    private const string Header = "# The names of AsmFoundation.Sdk.InlineAssembly: checked by GivenAPublicSurface; ASMSDK_TEST_ACCEPT=1 writes it anew.";

    /// <summary>A property of the package's own that its build reads and the project may set.</summary>
    /// <returns>Matches with the property's name in the group "name".</returns>
    [GeneratedRegex(@"\$\((?<name>Asm\w+)\)")]
    private static partial Regex Setting { get; }

    /// <summary>A code where one of the package's parts gives it: as a string, as an attribute of MSBuild's tasks, or in a message for MSBuild.</summary>
    /// <returns>Matches with the code in the group "code".</returns>
    [GeneratedRegex(@"""(?<code>ASM\d{4})""|(?:error|warning) (?<code>ASM\d{4}):")]
    private static partial Regex Code { get; }

    /// <summary>The names in the package's files are those of the list.</summary>
    [Fact]
    public void It_is_the_one_that_was_reviewed()
    {
        string[] now = [.. Words().Concat(OfTheBuild()).Concat(Codes()).Distinct().Order(StringComparer.Ordinal)];
        // Whoever reads the files from elsewhere than they are would find nothing, and nothing missing either.
        Assert.Contains("property AsmInlineToolsPath", now);
        Assert.Contains("word AsmTexts InlineAssembly.asm { get; set; }", now);
        Assert.Contains("code ASM0201", now);

        if (Environment.GetEnvironmentVariable("ASMSDK_TEST_ACCEPT") == "1") File.WriteAllText(Path.Combine(Folder(), "Surface.Shipped.txt"), string.Join('\n', now.Prepend(Header)) + "\n");
        else
        {
            string[] shipped = [.. Resource("Surface.Shipped.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l[0] != '#')];
            Assert.True(now.SequenceEqual(shipped), $"new:\n{string.Join('\n', now.Except(shipped))}\ngone:\n{string.Join('\n', shipped.Except(now))}\nIf that is on purpose, run this test with ASMSDK_TEST_ACCEPT=1, and explain the change in the CHANGELOG");
        }

        // The list lies beside this file.
        static string Folder([CallerFilePath] string here = "") => Path.GetDirectoryName(here)!;
    }

    /// <summary>The types that the package adds to a project, and their members. "internal" ones count: they are in the project's own assembly.</summary>
    /// <returns>A line for each.</returns>
    private static IEnumerable<string> Words()
    {
        var form = new SymbolDisplayFormat(
            memberOptions: SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeRef,
            parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeModifiers, genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
            propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor, miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);
        CSharpCompilation compilation = Harness.Valid("");
        foreach (INamedTypeSymbol type in compilation.GlobalNamespace.GetNamespaceMembers().Single(n => n.Name == "AsmFoundation").GetTypeMembers())
        {
            yield return $"word {type.TypeKind.ToString().ToLowerInvariant()} AsmFoundation.{type.Name}";
            foreach (ISymbol member in type.GetMembers())
                if (!member.IsImplicitlyDeclared && member.DeclaredAccessibility != Accessibility.Private && member is not IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet })
                    yield return "word " + member.ToDisplayString(form);
        }
    }

    /// <summary>What the package's MSBuild files define or read. A name that begins with an underscore is nobody else's business.</summary>
    /// <returns>A line for each.</returns>
    private static IEnumerable<string> OfTheBuild()
    {
        foreach (string file in Names("build/"))
        {
            string text = Resource(file);
            foreach (XElement element in XDocument.Parse(text).Descendants())
            {
                string? line = element.Name.LocalName switch
                {
                    "Target" => $"target {(string?)element.Attribute("Name")}",
                    "UsingTask" => $"task {((string?)element.Attribute("TaskName"))?.Split('.').Last()}",
                    _ when element.Parent?.Name.LocalName == "PropertyGroup" => $"property {element.Name.LocalName}",
                    _ when element.Parent?.Name.LocalName == "ItemGroup" => $"item {element.Name.LocalName}",
                    _ => null,
                };
                if (line is not null && !line.Contains(" _", StringComparison.Ordinal)) yield return line;
            }
            foreach (Match read in Setting.Matches(text)) yield return $"property {read.Groups["name"].Value}";
        }
    }

    /// <summary>The codes of the checks, of the build step and of the MSBuild files.</summary>
    /// <returns>A line for each.</returns>
    private static IEnumerable<string> Codes() =>
        new AsmAnalyzer().SupportedDiagnostics.Select(d => d.Id)
            .Concat(Names("build/").Concat(Names("code/")).SelectMany(n => Code.Matches(Resource(n)).Select(m => m.Groups["code"].Value)))
            .Select(c => $"code {c}");

    /// <summary>The files that are compiled into the tests under one folder.</summary><param name="folder">The folder with its slash.</param><returns>Their names.</returns>
    private static IEnumerable<string> Names(string folder) => typeof(GivenAPublicSurface).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(folder, StringComparison.Ordinal));

    /// <summary>A file that is compiled into the tests.</summary><param name="name">Its name.</param><returns>Its text, with \n between the lines.</returns>
    private static string Resource(string name)
    {
        using var reader = new StreamReader(typeof(GivenAPublicSurface).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }
}
