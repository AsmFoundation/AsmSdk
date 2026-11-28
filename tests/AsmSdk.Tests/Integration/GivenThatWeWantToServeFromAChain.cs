using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// An ASP.NET Core minimal API (<c>Microsoft.NET.Sdk.Web</c>) whose endpoint answers with what
/// asm code two packages down computes, built and run, then published for this machine and run
/// again. Mirrors dotnet/sdk's GivenThatWeWantToPublishAWebApp (Microsoft.NET.Publish.Tests),
/// with native code under the endpoint.
/// </summary>
/// <remarks>
/// <para>
/// The plan left the proof to this phase: an in-process TestServer, or the app on a free port.
/// The app proves it alone, with no package beyond the chain's: it listens on
/// <c>http://127.0.0.1:0</c> (Kestrel picks a free port), sends one real HTTP request to its own
/// endpoint, prints the answer and stops. So the request goes through Kestrel and routing into
/// the asm code, and the test needs no port of its own or a second process to stop.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToServeFromAChain(SdkUnderTest sdk)
{
    /// <summary>The web app: an endpoint over the wrapper package, and one request to it.</summary>
    private const string WebSource = """
        // Written by GivenThatWeWantToServeFromAChain: a minimal API over the chain, which calls itself once.
        using System.Net.Http;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Hosting;

        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        // Port 0: Kestrel takes a free one, which app.Urls names once the server has started.
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        WebApplication app = builder.Build();
        app.MapGet("/add", (int a, int b) => "chain: " + global::Chain.Wrap.Api.Add(a, b));
        await app.StartAsync();
        using (var client = new HttpClient())
        {
            string url = System.Linq.Enumerable.First(app.Urls);
            System.Console.WriteLine(await client.GetStringAsync(url + "/add?a=40&b=2"));
        }

        await app.StopAsync();
        return 0;

        """;

    /// <summary>
    /// The minimal API answers its own request with the chain's sum: built, and again published
    /// for this machine, where the asm library is beside the app.
    /// </summary>
    [Fact]
    public void It_answers_a_request_with_the_asm_result_and_publishes_with_the_library()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddApp("Web", DotnetLanguage.CSharp, [new("Wrap")], configure: web =>
            {
                web.Sdk = "Microsoft.NET.Sdk.Web";
                web.Sources.Clear();
                web.Sources.Add(("Program.cs", WebSource));
            });
        chain.PackRequired();

        chain.Build("Web").ShouldPass();
        chain.RunBuilt("Web").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("Web"));

        chain.Publish("Web", PublishForm.Rid).ShouldPass();
        Assert.Equal([BuildOutput.NativeFileName("chainadd", Repo.HostRid)], BuildOutput.NativeFiles(chain.PublishFolder("Web", PublishForm.Rid), "chainadd"));
        chain.RunPublished("Web", PublishForm.Rid).ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("Web"));
    }
}
