using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Publish;

/// <summary>
/// <c>dotnet publish -t:PublishContainer</c> of a .NET app that references an asm library,
/// mirroring dotnet/sdk's container publish tests (Microsoft.NET.Build.Containers tests): the
/// image's app layer carries the library the app loads, and the image runs.
/// </summary>
/// <remarks>
/// <para>
/// The image goes to a tar archive (ContainerArchiveOutputPath), which needs no Docker: only
/// the base image is downloaded, mcr.microsoft.com/dotnet/runtime:10.0, about 85 MB, on every
/// run (the owner chose "Always, in the suite" over an opt-in, 2026-11-27). The RID is Linux
/// on this machine's CPU, so that where Docker runs Linux containers the test also loads the
/// image, runs it, and removes it.
/// </para>
/// <para>
/// Measured by hand first (2026-11-27, win-x64): the top layer held app/App, App.dll,
/// App.deps.json (with libadd.so as a native asset) and app/libadd.so, and the app ran on Linux.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToPublishAContainer(SdkUnderTest sdk)
{
    /// <summary>
    /// The image's app layer holds the app and this CPU's Linux build of the library, its
    /// deps.json names the library, and, where Docker runs Linux containers, the image runs and
    /// prints the sum the asm code computed.
    /// </summary>
    [Fact]
    public void It_puts_the_asm_library_in_the_image()
    {
        string rid = Repo.HostRid.EndsWith("-arm64", StringComparison.Ordinal) ? "linux-arm64" : "linux-x64";
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64;linux-arm64;win-x64" });
        string projects = Path.GetDirectoryName(asset.ProjectFolder)!;
        ConsumerProjects.WriteCSharp(projects, "App", "net10.0", "../Lib/Lib.asmproj");
        string archive = Path.Combine(asset.Root, "image.tar.gz");
        // One repository per copy (its folder name ends in a hash), so parallel runs never share a tag.
        string repository = "asmsdk-test-" + Path.GetFileName(asset.Root)[^8..].ToLowerInvariant();

        new PublishCommand(sdk, asset, "../App/App.csproj").Execute(
            "-t:PublishContainer", "-r", rid, $"-p:ContainerArchiveOutputPath={archive}", $"-p:ContainerRepository={repository}").ShouldPass();

        (List<string> files, string deps) = AppLayer(archive);
        Assert.Contains("app/libadd.so", files);
        Assert.Contains("app/App.dll", files);
        Assert.Contains("\"libadd.so\"", deps);
        if (LinuxRunner.DockerRunsLinuxContainers())
        {
            Command.Run("docker", ["load", "-i", archive], asset.Root).ShouldPass();
            try
            {
                Command.Run("docker", ["run", "--rm", repository + ":latest"], asset.Root).ShouldPass().ShouldHaveStdOutContaining(ConsumerProjects.Expected);
            }
            finally
            {
                // The image is this test's alone: leave nothing in the machine's Docker.
                Command.Run("docker", ["rmi", "--force", repository + ":latest"], asset.Root);
            }
        }
    }

    /// <summary>
    /// The files of the image layer that holds the app (the one with entries under app/), and the
    /// text of its App.deps.json. The archive is a docker-archive tar (gzip or not) whose layers
    /// are tars themselves, read one at a time.
    /// </summary>
    /// <param name="archive">The image archive.</param>
    /// <returns>The layer's file names (app/..., forward slashes) and App.deps.json's text.</returns>
    /// <exception cref="IOException">The archive cannot be read.</exception>
    /// <exception cref="InvalidDataException">The archive or a layer is not a tar.</exception>
    /// <exception cref="Xunit.Sdk.XunitException">No layer holds the app.</exception>
    private static (List<string> Files, string Deps) AppLayer(string archive)
    {
        using FileStream file = File.OpenRead(archive);
        // The gzip magic number; '&', not '&&', so both bytes are read whatever the first is.
        // The containers SDK wrote a plain tar under the .tar.gz name (measured), so both forms are read.
        bool gzip = file.ReadByte() == 0x1f & file.ReadByte() == 0x8b;
        file.Position = 0;
        using Stream stream = gzip ? new GZipStream(file, CompressionMode.Decompress) : file;
        using var outer = new TarReader(stream);
        while (outer.GetNextEntry() is { } entry)
        {
            if (entry.DataStream is null || !entry.Name.EndsWith(".tar", StringComparison.Ordinal))
            {
                continue;
            }

            using var layer = new MemoryStream();
            entry.DataStream.CopyTo(layer);
            layer.Position = 0;
            // The base image's layers are gzip blobs under the name layer.tar (measured: TarReader
            // failed on them with "Unable to parse number"; tar -xf had unpacked them silently).
            using Stream content = layer.Length > 2 && layer.GetBuffer()[0] == 0x1f && layer.GetBuffer()[1] == 0x8b
                ? new GZipStream(layer, CompressionMode.Decompress, leaveOpen: true)
                : layer;
            var files = new List<string>();
            string deps = "";
            using var inner = new TarReader(content);
            while (inner.GetNextEntry() is { } item)
            {
                string name = item.Name.TrimStart('.', '/');
                if (!name.StartsWith("app/", StringComparison.Ordinal) || item.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                {
                    continue;
                }

                files.Add(name);
                if (name == "app/App.deps.json" && item.DataStream is not null)
                {
                    using var reader = new StreamReader(item.DataStream, Encoding.UTF8);
                    deps = reader.ReadToEnd();
                }
            }

            if (files.Count != 0)
            {
                return (files, deps);
            }
        }

        throw new Xunit.Sdk.XunitException($"No layer of {archive} holds the app (app/...).");
    }
}
