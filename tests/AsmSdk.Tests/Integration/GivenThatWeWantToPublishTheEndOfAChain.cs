using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// The app at the top of a three-level package chain (asm package, wrapper package, library
/// package, app), in C# and in F#, published in each of .NET's six forms for this machine and
/// run from its publish folder: framework-dependent for one RID, self-contained, single file,
/// NativeAOT, trimmed and ReadyToRun. Mirrors dotnet/sdk's publish tests of those forms
/// (Microsoft.NET.Publish.Tests: GivenThatWeWantToPublishAnAppWithLibrariesAndRid,
/// GivenThatWeWantToPublishASingleFileApp, GivenThatWeWantToPublishAnAotApp,
/// GivenThatWeWantToPublishReadyToRun; Microsoft.NET.ILLink.Tests: GivenThatWeWantToRunILLink),
/// with native code three packages down.
/// </summary>
/// <remarks>
/// <para>
/// In every form the asm library lands beside the app: a single file leaves native libraries
/// outside its bundle (.NET bundles them only with <c>IncludeNativeLibrariesForSelfExtract</c>),
/// and NativeAOT loads them from beside the executable, as .NET's own probing does.
/// </para>
/// <para>
/// Every form must publish without a warning (the copies' <c>TreatWarningsAsErrors</c>), F#
/// included: the chain's F# app prints with <c>Console.WriteLine</c>, because FSharp.Core's
/// printf is not NativeAOT-safe (measured 2026-11-28: IL2104 and IL3053 for FSharp.Core, then a
/// <c>NotSupportedException</c> at run time). NativeAOT rows skip where the machine has no
/// platform linker.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToPublishTheEndOfAChain(SdkUnderTest sdk)
{
    /// <summary>
    /// One language and one form: the chain is packed, the app published for this machine in
    /// that form, the library is beside it (one file, this machine's build), a single file keeps
    /// the levels' assemblies inside its bundle, and the published app prints the chain's sum.
    /// </summary>
    /// <param name="language">The language of every .NET level (wrapper, library, app).</param>
    /// <param name="form">How the app is published.</param>
    [Theory]
    [InlineData(DotnetLanguage.CSharp, PublishForm.Rid)]
    [InlineData(DotnetLanguage.CSharp, PublishForm.SelfContained)]
    [InlineData(DotnetLanguage.CSharp, PublishForm.SingleFile)]
    [InlineData(DotnetLanguage.CSharp, PublishForm.NativeAot)]
    [InlineData(DotnetLanguage.CSharp, PublishForm.Trimmed)]
    [InlineData(DotnetLanguage.CSharp, PublishForm.ReadyToRun)]
    [InlineData(DotnetLanguage.FSharp, PublishForm.Rid)]
    [InlineData(DotnetLanguage.FSharp, PublishForm.SelfContained)]
    [InlineData(DotnetLanguage.FSharp, PublishForm.SingleFile)]
    [InlineData(DotnetLanguage.FSharp, PublishForm.NativeAot)]
    [InlineData(DotnetLanguage.FSharp, PublishForm.Trimmed)]
    [InlineData(DotnetLanguage.FSharp, PublishForm.ReadyToRun)]
    public void It_runs_the_published_app_three_packages_above_the_asm_library(DotnetLanguage language, PublishForm form)
    {
        ChainAsset chain = sdk.CreateChain($"{language}-{form}")
            .AddAsm()
            .AddLibrary("L2", language, [new("Asm")])
            .AddLibrary("L3", language, [new("L2")])
            .AddApp("App", language, [new("L3")]);
        chain.PackRequired();

        CommandResult publish = chain.Publish("App", form);
        if (form == PublishForm.NativeAot)
        {
            NativeLayoutTests.SkipWithoutNativeAotLinker(publish);
        }

        publish.ShouldPass();
        string folder = chain.PublishFolder("App", form);
        Assert.Equal([BuildOutput.NativeFileName("chainadd", Repo.HostRid)], BuildOutput.NativeFiles(folder, "chainadd"));
        if (form == PublishForm.SingleFile)
        {
            // The bundle is the app's only managed file: the levels' assemblies are inside it.
            Assert.False(File.Exists(Path.Combine(folder, "L3.dll")), "the single-file publish left L3.dll outside the bundle");
        }

        chain.RunPublished("App", form).ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }
}
