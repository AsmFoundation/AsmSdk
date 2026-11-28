using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// An asm program in a package chain: the program is packed, a C# library package starts it as
/// a helper process (finding it as the programs guide shows: the folders deps.json names, then
/// the app's own), and an app takes only the library's package. The program's exit status is the
/// answer, so the app prints what the program computed. dotnet/sdk has no native helper process
/// to mirror; this is the programs guide's "A program as a dependency" through two packages.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToChainAnAsmProgram(SdkUnderTest sdk)
{
    /// <summary>The program's x64 code: a libc program whose main returns 42, the chain's answer.</summary>
    private const string ProgramNasm = """
        ; Written by GivenThatWeWantToChainAnAsmProgram: int main(void) { return 42; }.
        FUNCTION main
            mov     eax, 42
            RETURN
        ENDFUNCTION

        %ifdef LINUX
        section .note.GNU-stack noalloc noexec nowrite progbits
        %endif

        """;

    /// <summary>The program's ARM64 code (GNU syntax for llvm-mc).</summary>
    private const string ProgramGnu = """
        // Written by GivenThatWeWantToChainAnAsmProgram: int main(void) { return 42; }.
        FUNCTION main
            mov     w0, #42
            ret
        ENDFUNCTION main

        .ifdef LINUX
            .section .note.GNU-stack,"",%progbits
        .endif

        """;

    /// <summary>The C# library that starts the program and returns its exit status (the chain's Api.Add shape, so the app is the chain's own).</summary>
    private const string StarterSource = """
        // Written by GivenThatWeWantToChainAnAsmProgram: starts the asm program it gets by package.
        using System;
        using System.Collections.Generic;
        using System.Diagnostics;
        using System.IO;
        using System.Linq;

        namespace Chain.Starter
        {
            /// <summary>Runs the asm program; its exit status is the sum.</summary>
            public static class Api
            {
                /// <summary>What the program computes (it ignores the arguments: its answer is fixed).</summary>
                /// <param name="a">Unused.</param>
                /// <param name="b">Unused.</param>
                /// <returns>The program's exit status.</returns>
                public static int Add(int a, int b)
                {
                    using Process process = Process.Start(new ProcessStartInfo(FindProgram("chainprog")) { UseShellExecute = false })!;
                    process.WaitForExit();
                    return process.ExitCode;
                }

                /// <summary>The program, where the .NET host says native files are (deps.json), else beside the app.</summary>
                /// <param name="name">The program's name without .exe.</param>
                /// <returns>Its path.</returns>
                /// <exception cref="FileNotFoundException">No folder has it: the package delivered no build for this platform.</exception>
                private static string FindProgram(string name)
                {
                    string file = OperatingSystem.IsWindows() ? name + ".exe" : name;
                    var folders = new List<string>();
                    if (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") is string list)
                    {
                        folders.AddRange(list.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
                    }

                    folders.Add(AppContext.BaseDirectory);
                    return folders.Select(folder => Path.Combine(folder, file)).FirstOrDefault(File.Exists)
                        ?? throw new FileNotFoundException(file + " was not delivered for this platform", file);
                }
            }
        }

        """;

    /// <summary>
    /// The program's package has every RID's program under <c>runtimes/&lt;rid&gt;/native/</c>;
    /// the app, two packages up, gets them all in its portable build and its RID's beside it
    /// after a publish for this machine, and the library finds and starts it both times: the app
    /// prints the program's exit status.
    /// </summary>
    [Fact]
    public void It_starts_an_asm_program_that_arrives_two_packages_down()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm("Program", assemblyName: "chainprog", configure: program =>
            {
                program.Properties["OutputType"] = "Exe";
                program.Properties["TargetFramework"] = "libc";
                program.Files["add.asm"] = ProgramNasm;
                program.Files["add.s"] = ProgramGnu;
            })
            .AddLibrary("Starter", DotnetLanguage.CSharp, [new("Program")], configure: starter =>
            {
                starter.Sources.Clear();
                starter.Sources.Add(("Starter.cs", StarterSource));
            })
            .AddApp("App", DotnetLanguage.CSharp, [new("Starter")]);
        chain.PackRequired();

        IReadOnlyList<string> programs = [.. chain.AsmRids("Program").Select(rid => $"runtimes/{rid}/native/" + (rid.StartsWith("win-", StringComparison.Ordinal) ? "chainprog.exe" : "chainprog")).Order(StringComparer.Ordinal)];
        Assert.Equal(programs, chain.Package("Program").EntriesUnder("runtimes/").Where(entry => !entry.EndsWith(".pdb", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

        chain.Build("App").ShouldPass();
        string output = chain.OutputFolder("App");
        Assert.All(programs, program => Assert.True(File.Exists(Path.Combine(output, program)), $"{program} is not in the app's build output"));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));

        chain.Publish("App", PublishForm.Rid).ShouldPass();
        string beside = OperatingSystem.IsWindows() ? "chainprog.exe" : "chainprog";
        Assert.True(File.Exists(Path.Combine(chain.PublishFolder("App", PublishForm.Rid), beside)), $"{beside} is not beside the published app");
        chain.RunPublished("App", PublishForm.Rid).ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }
}
