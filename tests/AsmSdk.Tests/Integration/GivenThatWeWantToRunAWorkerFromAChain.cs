using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// A worker service (<c>Microsoft.NET.Sdk.Worker</c>, the generic host and a
/// <c>BackgroundService</c>) that calls asm code two packages down, logs the result and stops
/// the host: built, run, and published for this machine. dotnet/sdk has no worker test of its
/// own to mirror; this is the shape <c>dotnet new worker</c> writes.
/// </summary>
/// <remarks>
/// The host comes from <c>Microsoft.Extensions.Hosting</c> 10.0.1, the version the .NET 10
/// worker template takes; the Worker SDK adds none of it by itself.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToRunAWorkerFromAChain(SdkUnderTest sdk)
{
    /// <summary>The worker: the host runs one background service, which calls the chain and stops the host.</summary>
    private const string WorkerSource = """
        // Written by GivenThatWeWantToRunAWorkerFromAChain: a worker service over the chain.
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Hosting;

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddHostedService<ChainWorker>();
        builder.Build().Run();
        return 0;

        /// <summary>Calls the chain once, prints the sum, and asks the host to stop.</summary>
        /// <param name="lifetime">The host's lifetime, which the worker stops.</param>
        internal sealed class ChainWorker(IHostApplicationLifetime lifetime) : BackgroundService
        {
            /// <summary>The worker's one pass.</summary>
            /// <param name="stoppingToken">The host's stop signal (unused: the pass is immediate).</param>
            /// <returns>A completed task.</returns>
            protected override Task ExecuteAsync(CancellationToken stoppingToken)
            {
                System.Console.WriteLine("chain: " + global::Chain.Wrap.Api.Add(40, 2));
                lifetime.StopApplication();
                return Task.CompletedTask;
            }
        }

        """;

    /// <summary>
    /// The worker prints the chain's sum and stops by itself (exit 0), after a build and after a
    /// publish for this machine, where the asm library is beside it.
    /// </summary>
    [Fact]
    public void It_runs_a_worker_that_calls_the_asm_code_and_stops()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddApp("Worker", DotnetLanguage.CSharp, [new("Wrap")], configure: worker =>
            {
                worker.Sdk = "Microsoft.NET.Sdk.Worker";
                worker.Sources.Clear();
                worker.Sources.Add(("Program.cs", WorkerSource));
                worker.References.Add(TestReference.Package("Microsoft.Extensions.Hosting", "10.0.1"));
            });
        chain.PackRequired();

        chain.Build("Worker").ShouldPass();
        chain.RunBuilt("Worker").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("Worker"));

        chain.Publish("Worker", PublishForm.Rid).ShouldPass();
        Assert.Equal([BuildOutput.NativeFileName("chainadd", Repo.HostRid)], BuildOutput.NativeFiles(chain.PublishFolder("Worker", PublishForm.Rid), "chainadd"));
        chain.RunPublished("Worker", PublishForm.Rid).ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("Worker"));
    }
}
