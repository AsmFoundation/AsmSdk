using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// The F# bindings (dotnet-integration plan, phase 9): an F# project that references an asm
/// library, by project or by package, gets the library's baseline in F#, with the C# baseline's
/// names, in every shape the AsmBindings settings choose. The programs call every kind of
/// function and fill every kind of struct, so a wrong type or a field at another offset gives a
/// wrong number. dotnet/sdk has no native bindings to mirror; the C# counterparts are
/// BindingsTests and StructTests.
/// </summary>
/// <remarks>
/// <para>
/// What the F# baseline writes differently from the C# one is in FSharpEmitter's remarks
/// (externs in modules, nativeptr, a delegate's pointer for a callback, an array as one field
/// per element, no span overloads); measured with the F# compiler before the writer was written.
/// </para>
/// <para>
/// The ProjectReference rows copy tests/projects/NetBindingsFs and NetStructsFs with the asm
/// projects they reference; the package rows are chains (each its own feed and version).
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantFSharpBindings(SdkUnderTest sdk)
{
    /// <summary>
    /// NetBindingsFs calls ApiProto's six functions through the F# baseline alone: two integers,
    /// a function named like its file (AnswerAsm.Answer), a double, a UTF-8 string, a pointer and
    /// length (pinned by the program: no span overloads in F#), and a callback (a delegate's
    /// pointer). Every line must come out right on this machine, as NetBindings's do.
    /// </summary>
    [Fact]
    public void It_calls_every_kind_of_function_through_the_FSharp_baseline()
    {
        TestAsset asset = sdk.CopyTestAsset("NetBindingsFs");
        new BuildCommand(sdk, asset).Execute("-c", "Release").ShouldPass();
        string baseline = File.ReadAllText(asset.Path("obj", "Release", "net10.0", "AsmBindings", "Apiproto.g.fs"));
        Assert.Contains("module internal AnswerAsm =", baseline, StringComparison.Ordinal);
        Assert.Contains("namespace Apiproto.Simd", baseline, StringComparison.Ordinal);
        Assert.Contains("[<global.System.Runtime.InteropServices.SuppressGCTransition>]", baseline, StringComparison.Ordinal);

        CommandResult run = Command.Run("dotnet", [asset.Path("bin", "Release", "net10.0", "NetBindingsFs.dll")], asset.ProjectFolder).ShouldPass();
        Assert.Equal(["add_ints 42", "answer 42", "halve 2.5", "name_length 5", "sum_bytes 10", "apply 42"],
            run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// NetStructsFs fills each of ApiStruct's structs in F# and has the asm code read them back:
    /// the same answers as NetStructs, and the asm code's size constants equal F#'s sizeof for
    /// every struct, so each field sits where the asm code reads it (the array's elements as
    /// fields of their own, the bool as one byte).
    /// </summary>
    [Fact]
    public void It_lays_out_every_kind_of_struct_as_the_asm_code_does()
    {
        TestAsset asset = sdk.CopyTestAsset("NetStructsFs");
        new BuildCommand(sdk, asset).Execute("-c", "Release").ShouldPass();
        CommandResult run = Command.Run("dotnet", [asset.Path("bin", "Release", "net10.0", "NetStructsFs.dll")], asset.ProjectFolder).ShouldPass();
        Assert.Equal(["rect_area 15", "point_set 40 2", "state_sum 144", "sorter_call 42", "mixed_get 42", "sizes 8=8 20=20 112=112 24=24 24=24"],
            run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// Every shape of the F# baseline compiles, in a project that references ApiProto and
    /// ApiStruct and uses nothing of them (so only the baseline is judged), and says what the
    /// shape asks for: a module or a class, overridable members, a sealed class, public types, a
    /// folder's or the whole library's class.
    /// </summary>
    /// <param name="nesting">AsmBindingsNesting.</param>
    /// <param name="classKind">AsmBindingsClassKind.</param>
    /// <param name="isVirtual">AsmBindingsVirtual.</param>
    /// <param name="isSealed">AsmBindingsSealed.</param>
    /// <param name="visibility">AsmBindingsVisibility.</param>
    /// <param name="marker">A line of the shape's baseline (Apiproto.g.fs) that only that shape writes.</param>
    [Theory]
    [InlineData("Files", "Static", "false", "false", "Internal", "module internal Add =")]
    [InlineData("Folders", "Static", "false", "false", "Public", "module public Simd =")]
    [InlineData("Flat", "Static", "false", "false", "Internal", "module internal Api =")]
    [InlineData("Files", "Instance", "false", "false", "Internal", "type internal Add() =")]
    [InlineData("Files", "Instance", "true", "false", "Public", "    abstract AddInts: a: int32 * b: int32 -> int32")]
    [InlineData("Folders", "Instance", "false", "true", "Internal", "[<Sealed>]")]
    public void It_compiles_every_shape_of_the_FSharp_baseline(string nesting, string classKind, string isVirtual, string isSealed, string visibility, string marker)
    {
        TestAsset asset = sdk.CopyTestAsset("NetBindingsFs", identifier: $"{nesting}-{classKind}-{isVirtual}-{isSealed}-{visibility}");
        // The program would not compile against another shape's names: an empty one judges the baseline alone.
        asset.WithFile("Program.fs", "module Program\n\n[<EntryPoint>]\nlet main _ = 0\n");
        new BuildCommand(sdk, asset).Execute("-c", "Release",
            $"-p:AsmBindingsNesting={nesting}", $"-p:AsmBindingsClassKind={classKind}", $"-p:AsmBindingsVirtual={isVirtual}",
            $"-p:AsmBindingsSealed={isSealed}", $"-p:AsmBindingsVisibility={visibility}").ShouldPass();
        string baseline = File.ReadAllText(asset.Path("obj", "Release", "net10.0", "AsmBindings", "Apiproto.g.fs"));
        Assert.Contains(marker + "\n", baseline, StringComparison.Ordinal);
    }

    /// <summary>
    /// The two settings F# cannot follow are said (ASM0150, warnings) and the build goes on:
    /// ProtectedInternal makes the bindings public (F# has no protected access), and span
    /// overloads asked for are not written.
    /// </summary>
    [Fact]
    public void It_warns_ASM0150_for_the_settings_FSharp_cannot_follow()
    {
        TestAsset asset = sdk.CopyTestAsset("NetBindingsFs");
        asset.WithFile("Program.fs", "module Program\n\n[<EntryPoint>]\nlet main _ = 0\n");
        CommandResult build = new BuildCommand(sdk, asset).Execute("-c", "Release",
            "-p:AsmBindingsClassKind=Instance", "-p:AsmBindingsVisibility=ProtectedInternal", "-p:AsmBindingsSpanOverloads=true", "-p:TreatWarningsAsErrors=false")
            .ShouldPass()
            .ShouldReport("ASM0150")
            .ShouldHaveStdOutContaining("F# has no protected access")
            .ShouldHaveStdOutContaining("have no span overloads");
        Assert.Contains("type public Add() =\n", File.ReadAllText(asset.Path("obj", "Release", "net10.0", "AsmBindings", "Apiproto.g.fs")), StringComparison.Ordinal);
    }

    /// <summary>
    /// An asm package carries both baselines (<c>contentFiles/cs</c> and <c>contentFiles/fs</c>,
    /// each listed in the nuspec as a Compile item), and an F# app that takes the package by
    /// version calls the F# one, in the default shape and in a shape of its own (instance
    /// classes with overridable members, public): the package's targets choose the layout with
    /// the symbols they add to the app's DefineConstants.
    /// </summary>
    /// <param name="classKind">The app's AsmBindingsClassKind.</param>
    [Theory]
    [InlineData("Static")]
    [InlineData("Instance")]
    public void It_packs_both_baselines_and_an_FSharp_app_calls_the_package_one(string classKind)
    {
        bool instance = classKind == "Instance";
        ChainAsset chain = sdk.CreateChain(classKind)
            .AddAsm()
            .AddApp("App", DotnetLanguage.FSharp, [new("Asm")], configure: app =>
            {
                if (instance)
                {
                    app.Properties["AsmBindingsClassKind"] = "Instance";
                    app.Properties["AsmBindingsVirtual"] = "true";
                    app.Properties["AsmBindingsVisibility"] = "Public";
                    // The instance shape is called through an object: the chain's source calls
                    // the static one, so the app's own source is written here.
                    app.Sources.Clear();
                    app.Sources.Add(("Program.fs",
                        "module Program\n\n[<EntryPoint>]\nlet main _ =\n" +
                        "    let adder = Chainadd.Add()\n" +
                        "    System.Console.WriteLine(\"chain: \" + string (adder.AddInts(40, 2)))\n" +
                        "    0\n"));
                }
            });
        chain.PackRequired();

        NuGetPackage asm = chain.Package("Asm");
        Assert.Contains("contentFiles/cs/net7.0/AsmBindings/chainadd.cs.pp", asm.Entries);
        Assert.Contains("contentFiles/fs/net7.0/AsmBindings/chainadd.fs.pp", asm.Entries);
        string nuspec = asm.Nuspec.ToString();
        Assert.Contains("cs/net7.0/AsmBindings/chainadd.cs.pp", nuspec, StringComparison.Ordinal);
        Assert.Contains("fs/net7.0/AsmBindings/chainadd.fs.pp", nuspec, StringComparison.Ordinal);

        chain.Build("App").ShouldPass();
        Assert.Contains(chain.BindingsType("Asm"), BuildOutput.TypeNames(chain.AssemblyFile("App")));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }
}
