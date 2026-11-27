using System.Text;

namespace AsmSdk.Tests.Infrastructure.TestFramework;

/// <summary>
/// .NET programs that consume an asm library, written into a test's copy beside the library
/// (<see cref="TestAsmProject"/>): C# for any target framework (.NET or .NET Framework), F#
/// and Visual Basic. Each calls <c>add_ints(40, 2)</c> of the asm library named "add" (the
/// asmlib template's function, <see cref="TestAsmProject.AddIntsNasm"/>) through a plain
/// <c>[DllImport("add")]</c>, prints <see cref="Expected"/> and returns 0 when the sum is 42.
/// </summary>
/// <remarks>
/// <para>
/// A plain DllImport, not the generated bindings or [LibraryImport]: it compiles in every
/// language and framework these programs test (F#, VB, C# 7.3 on .NET Framework), so what a
/// test measures is the SDK's delivery and loading of the library, never the bindings.
/// </para>
/// <para>
/// The C# source avoids every feature newer than C# 7.3 (no top-level statements, no
/// file-scoped namespace), the default of a .NET Framework project, so one program serves
/// .NET Framework and .NET alike.
/// </para>
/// </remarks>
internal static class ConsumerProjects
{
    /// <summary>What every consumer prints when the library loaded and answered.</summary>
    public const string Expected = "add_ints(40, 2) = 42";

    /// <summary>Writes a C# console program that references an asm library.</summary>
    /// <param name="projectsFolder">The copy's projects folder (the asm library's folder's parent).</param>
    /// <param name="name">The program's name: its folder, project file and assembly.</param>
    /// <param name="targetFramework">Its TargetFramework (net10.0, net8.0, net48, ...).</param>
    /// <param name="library">The asm library's project, relative to the program's folder ("../Lib/Lib.asmproj").</param>
    /// <param name="properties">More properties of the program's project, written in order; null for none.</param>
    /// <returns>The program's project file.</returns>
    /// <exception cref="IOException">The files cannot be written.</exception>
    public static string WriteCSharp(string projectsFolder, string name, string targetFramework, string library, IReadOnlyDictionary<string, string>? properties = null)
    {
        string program = """
            using System;
            using System.Runtime.InteropServices;

            /// <summary>Calls the asm library and prints the sum.</summary>
            internal static class Program
            {
                /// <summary>add_ints of the asm library "add".</summary>
                /// <param name="a">The first addend.</param>
                /// <param name="b">The second addend.</param>
                /// <returns>a + b, as the asm code computes it.</returns>
                [DllImport("add", EntryPoint = "add_ints")]
                private static extern int AddInts(int a, int b);

                /// <summary>Prints the sum.</summary>
                /// <returns>0 when the library answered 42, else 1 (the test reads the exit status too).</returns>
                private static int Main()
                {
                    int sum = AddInts(40, 2);
                    Console.WriteLine("add_ints(40, 2) = " + sum);
                    return sum == 42 ? 0 : 1;
                }
            }

            """;
        return Write(projectsFolder, name, ".csproj", targetFramework, library, properties, [], ("Program.cs", program));
    }

    /// <summary>Writes an F# console program that references an asm library.</summary>
    /// <param name="projectsFolder">The copy's projects folder.</param>
    /// <param name="name">The program's name.</param>
    /// <param name="targetFramework">Its TargetFramework.</param>
    /// <param name="library">The asm library's project, relative to the program's folder.</param>
    /// <returns>The program's project file.</returns>
    /// <exception cref="IOException">The files cannot be written.</exception>
    public static string WriteFSharp(string projectsFolder, string name, string targetFramework, string library)
    {
        string program = """
            // Calls the asm library and prints the sum: F# gets no generated bindings, so it declares the import.
            open System.Runtime.InteropServices

            module Native =
                [<DllImport("add", EntryPoint = "add_ints")>]
                extern int addInts(int a, int b)

            [<EntryPoint>]
            let main _ =
                let sum = Native.addInts(40, 2)
                printfn "add_ints(40, 2) = %d" sum
                if sum = 42 then 0 else 1

            """;
        // F# compiles the files its project lists, in order: the one source must be named.
        return Write(projectsFolder, name, ".fsproj", targetFramework, library, null, ["Program.fs"], ("Program.fs", program));
    }

    /// <summary>Writes a Visual Basic console program that references an asm library.</summary>
    /// <param name="projectsFolder">The copy's projects folder.</param>
    /// <param name="name">The program's name.</param>
    /// <param name="targetFramework">Its TargetFramework.</param>
    /// <param name="library">The asm library's project, relative to the program's folder.</param>
    /// <returns>The program's project file.</returns>
    /// <exception cref="IOException">The files cannot be written.</exception>
    public static string WriteVisualBasic(string projectsFolder, string name, string targetFramework, string library)
    {
        string program = """
            ' Calls the asm library and prints the sum: VB gets no generated bindings, so it declares the import.
            Imports System.Runtime.InteropServices

            Module Program
                <DllImport("add", EntryPoint:="add_ints")>
                Private Function AddInts(a As Integer, b As Integer) As Integer
                End Function

                Function Main() As Integer
                    Dim sum = AddInts(40, 2)
                    Console.WriteLine("add_ints(40, 2) = " & sum)
                    Return If(sum = 42, 0, 1)
                End Function
            End Module

            """;
        return Write(projectsFolder, name, ".vbproj", targetFramework, library, new Dictionary<string, string> { ["RootNamespace"] = name }, [], ("Program.vb", program));
    }

    /// <summary>Writes one program's project and source.</summary>
    /// <param name="projectsFolder">The copy's projects folder.</param>
    /// <param name="name">The program's name.</param>
    /// <param name="extension">The project file's extension (.csproj, .fsproj, .vbproj).</param>
    /// <param name="targetFramework">Its TargetFramework.</param>
    /// <param name="library">The asm library's project, relative to the program's folder.</param>
    /// <param name="properties">More properties, or null.</param>
    /// <param name="compileItems">Sources the project must list itself (F#), or none.</param>
    /// <param name="source">The source file's name and text.</param>
    /// <returns>The project file's path.</returns>
    /// <exception cref="IOException">The files cannot be written.</exception>
    private static string Write(string projectsFolder, string name, string extension, string targetFramework, string library,
        IReadOnlyDictionary<string, string>? properties, string[] compileItems, (string Name, string Text) source)
    {
        string folder = Path.Combine(projectsFolder, name);
        Directory.CreateDirectory(folder);
        var project = new StringBuilder();
        project.Append("<Project Sdk=\"Microsoft.NET.Sdk\">\n");
        project.Append("  <PropertyGroup>\n");
        project.Append("    <OutputType>Exe</OutputType>\n");
        project.Append("    <TargetFramework>").Append(targetFramework).Append("</TargetFramework>\n");
        foreach (KeyValuePair<string, string> property in properties ?? new Dictionary<string, string>())
        {
            project.Append("    <").Append(property.Key).Append('>').Append(property.Value).Append("</").Append(property.Key).Append(">\n");
        }

        project.Append("  </PropertyGroup>\n");
        project.Append("  <ItemGroup>\n");
        foreach (string item in compileItems)
        {
            project.Append("    <Compile Include=\"").Append(item).Append("\" />\n");
        }

        project.Append("    <ProjectReference Include=\"").Append(library).Append("\" />\n");
        project.Append("  </ItemGroup>\n");
        project.Append("</Project>\n");
        string projectFile = Path.Combine(folder, name + extension);
        File.WriteAllText(projectFile, project.ToString());
        File.WriteAllText(Path.Combine(folder, source.Name), source.Text);
        return projectFile;
    }
}
