using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// A cross-targeted asm library (<c>freestanding;libc</c>) through a C# wrapper: the package
/// carries both builds per RID (<c>runtimes/&lt;rid&gt;/nativeassets/netstandard1.0/</c> and
/// <c>netstandard2.0/</c>), and a .NET app gets the <c>libc</c> one, as a ProjectReference gives
/// a .NET project (references guide: "a .NET project the libc one"). The two builds answer
/// differently, so the app's output names the build it loaded. Mirrors dotnet/sdk's
/// GivenThatWeWantToPackACrossTargetedLibrary (Microsoft.NET.Pack.Tests) for native code.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToChainAFreestandingAndLibcPackage(SdkUnderTest sdk)
{
    /// <summary>The x64 code: a + b in the freestanding build, a + b + 100 in the libc build (the SDK defines LIBC there).</summary>
    private const string TwoBuildsNasm = """
        ; Written by GivenThatWeWantToChainAFreestandingAndLibcPackage: each build answers differently.
        PROTO int32_t add_ints(int32_t a, int32_t b)
        FUNCTION add_ints, 2
        %ifdef LIBC
            lea     eax, [ARG1 + ARG2 + 100]
        %else
            lea     eax, [ARG1 + ARG2]
        %endif
            RETURN
        ENDFUNCTION

        """;

    /// <summary>The ARM64 code (GNU syntax for llvm-mc), with the same difference.</summary>
    private const string TwoBuildsGnu = """
        // Written by GivenThatWeWantToChainAFreestandingAndLibcPackage: each build answers differently.
        PROTO int32_t add_ints(int32_t a, int32_t b)
        FUNCTION add_ints
            add     w0, w0, w1
        .ifdef LIBC
            add     w0, w0, #100
        .endif
            ret
        ENDFUNCTION add_ints

        """;

    /// <summary>
    /// The package has both frameworks' library for every RID; an app over the wrapper's package
    /// and an app over a wrapper that references the asm project directly both print 142, the
    /// libc build's answer.
    /// </summary>
    [Fact]
    public void It_gives_dotnet_the_libc_build_by_package_as_by_project()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm(configure: asm =>
            {
                asm.Properties["TargetFrameworks"] = "freestanding;libc";
                asm.Files["add.asm"] = TwoBuildsNasm;
                asm.Files["add.s"] = TwoBuildsGnu;
            })
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddLibrary("WrapInRepo", DotnetLanguage.CSharp, [new("Asm", Hop.Project)])
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")])
            .AddApp("AppInRepo", DotnetLanguage.CSharp, [new("WrapInRepo", Hop.Project)]);
        chain.PackRequired();

        IReadOnlyList<string> entries = chain.Package("Asm").EntriesUnder("runtimes/");
        foreach (string rid in chain.AsmRids("Asm"))
        {
            string file = BuildOutput.NativeFileName("chainadd", rid);
            Assert.Contains($"runtimes/{rid}/nativeassets/netstandard1.0/{file}", entries);
            Assert.Contains($"runtimes/{rid}/nativeassets/netstandard2.0/{file}", entries);
        }

        foreach (string app in new[] { "App", "AppInRepo" })
        {
            chain.Build(app).ShouldPass();
            chain.RunBuilt(app).ShouldPass().ShouldHaveStdOutContaining("chain: 142");
        }
    }
}
