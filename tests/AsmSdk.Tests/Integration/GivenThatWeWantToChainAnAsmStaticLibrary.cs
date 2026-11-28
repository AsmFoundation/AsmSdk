using System.Xml.Linq;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// Asm to asm through NuGet, then into .NET: a static library is packed, an asm shared library
/// takes that package by version and links it, is packed in turn, and a C# wrapper package and
/// an app take the shared library. The static library's code ends inside the shared library,
/// so neither its package nor its file reaches the .NET levels. dotnet/sdk has nothing native to
/// mirror here; the chain follows the references guide's "package → .asmproj" flow.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToChainAnAsmStaticLibrary(SdkUnderTest sdk)
{
    /// <summary>The static library's x64 code: <c>core_add(a, b) = a + b</c>, global for its users and exported by no image.</summary>
    private const string CoreNasm = """
        ; Written by GivenThatWeWantToChainAnAsmStaticLibrary: the static library's x64 code.
        ; int32_t core_add(int32_t a, int32_t b): a + b.
        HIDDEN_FUNCTION core_add, 2
            lea     eax, [ARG1 + ARG2]
            RETURN
        ENDFUNCTION

        """;

    /// <summary>The static library's ARM64 code (GNU syntax for llvm-mc).</summary>
    private const string CoreGnu = """
        // Written by GivenThatWeWantToChainAnAsmStaticLibrary: the static library's ARM64 code.
        // int32_t core_add(int32_t a, int32_t b): a + b.
        HIDDEN_FUNCTION core_add
            add     w0, w0, w1
            ret
        ENDFUNCTION core_add

        """;

    /// <summary>
    /// The shared library's x64 code: <c>add_ints</c> calls the linked <c>core_add</c>. The
    /// arguments are already where the call wants them; the extra 8 bytes align rsp for it.
    /// </summary>
    private const string CallerNasm = """
        ; Written by GivenThatWeWantToChainAnAsmStaticLibrary: add_ints through the static library.
        extern core_add
        PROTO int32_t add_ints(int32_t a, int32_t b)
        FUNCTION add_ints, 2
            sub     rsp, SHADOW_SPACE + 8
            call    core_add
            add     rsp, SHADOW_SPACE + 8
            RETURN
        ENDFUNCTION

        """;

    /// <summary>The shared library's ARM64 code: a frame record, then the call through the SDK's CALL (this OS's name for core_add).</summary>
    private const string CallerGnu = """
        // Written by GivenThatWeWantToChainAnAsmStaticLibrary: add_ints through the static library.
        PROTO int32_t add_ints(int32_t a, int32_t b)
        FUNCTION add_ints
            stp     x29, x30, [sp, #-16]!
            mov     x29, sp
            CALL    core_add
            ldp     x29, x30, [sp], #16
            ret
        ENDFUNCTION add_ints

        """;

    /// <summary>
    /// The static library's package has an archive per RID under <c>native/&lt;rid&gt;/freestanding/</c>
    /// and nothing under <c>runtimes/</c>; the shared library's package, whose reference to it is
    /// private, has every RID's library and no dependency on it. The app two levels up gets the
    /// shared library and no file of the static one, and prints what core_add computes.
    /// </summary>
    [Fact]
    public void It_links_a_static_library_package_into_an_asm_library_that_dotnet_takes()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm("Core", assemblyName: "chaincore", configure: core =>
            {
                core.Properties["OutputType"] = "StaticLibrary";
                core.Files["add.asm"] = CoreNasm;
                core.Files["add.s"] = CoreGnu;
            })
            .AddAsm(configure: asm =>
            {
                asm.Files["add.asm"] = CallerNasm;
                asm.Files["add.s"] = CallerGnu;
            })
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")]);
        // ChainAsset's references are .NET ones; the asm-to-asm one is written into the project.
        // Private: the archive's code is linked in, so the shared library's users need nothing of it.
        AddPackageReference(chain.ProjectFile("Asm"), ChainAsset.PackageId("Core"), chain.Version);
        chain.Pack("Core").ShouldPass();
        chain.PackRequired();

        NuGetPackage core = chain.Package("Core");
        Assert.Empty(core.EntriesUnder("runtimes/"));
        foreach (string rid in chain.AsmRids("Core"))
        {
            string archive = rid.StartsWith("win-", StringComparison.Ordinal) ? "chaincore.lib" : "libchaincore.a";
            Assert.Contains($"native/{rid}/freestanding/{archive}", core.Entries);
        }

        NuGetPackage asm = chain.Package("Asm");
        Assert.DoesNotContain(asm.Dependencies, dependency => dependency.Id == ChainAsset.PackageId("Core"));
        Assert.Equal(chain.NativePaths("Asm", "runtimes/{rid}/native"), asm.EntriesUnder("runtimes/").Order(StringComparer.Ordinal));

        chain.Build("App").ShouldPass();
        Assert.Empty(BuildOutput.NativeFiles(chain.OutputFolder("App"), "chaincore"));
        Assert.Empty(Directory.GetFiles(chain.OutputFolder("App"), "*chaincore*", SearchOption.AllDirectories));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }

    /// <summary>Adds a private PackageReference to an asm project's file (which ChainAsset writes without package references).</summary>
    /// <param name="projectFile">The .asmproj.</param>
    /// <param name="id">The package id.</param>
    /// <param name="version">Its version.</param>
    /// <exception cref="IOException">The project cannot be read or written.</exception>
    private static void AddPackageReference(string projectFile, string id, string version)
    {
        XDocument project = XDocument.Load(projectFile);
        project.Root!.Add(new XElement("ItemGroup",
            new XElement("PackageReference", new XAttribute("Include", id), new XAttribute("Version", version), new XAttribute("PrivateAssets", "all"))));
        project.Save(projectFile);
    }
}
