using System.Text.Json;

namespace AsmSdk.Tests.Infrastructure.TestFramework;

/// <summary>
/// A dotnet command on a test asset, as dotnet/sdk's command classes
/// (Microsoft.NET.TestFramework/Commands): the verb and the project are fixed, the test adds
/// its arguments to <see cref="Execute"/>.
/// </summary>
/// <remarks>
/// Every command runs through <c>SdkUnderTest.DotnetIn</c>: with the suite's environment (the
/// isolated NuGet cache, none of the host's MSBuild variables, no node reuse) and in the
/// project's folder, as a user's shell would be, so the muxer and NuGet find the copy's own
/// global.json and nuget.config first.
/// </remarks>
public abstract class SdkCommand
{
    /// <summary>Prepares a command on one project of a test asset.</summary>
    /// <param name="sdk">The SDK under test (the fixture), whose environment the command runs with.</param>
    /// <param name="asset">The test's copy.</param>
    /// <param name="relativeProject">
    /// The project or solution to run on, relative to the asset's project folder (for example
    /// "../NetConsumer/NetConsumer.csproj"), or null for the asset's main project.
    /// </param>
    /// <exception cref="InvalidOperationException">No project was named and the asset's folder has no single main project.</exception>
    private protected SdkCommand(SdkUnderTest sdk, TestAsset asset, string? relativeProject)
    {
        Sdk = sdk;
        Asset = asset;
        ProjectPath = relativeProject is null ? asset.ProjectFile : Path.GetFullPath(Path.Combine(asset.ProjectFolder, relativeProject));
        WorkingDirectory = Path.GetDirectoryName(ProjectPath)!;
    }

    /// <summary>The SDK under test.</summary>
    protected SdkUnderTest Sdk { get; }

    /// <summary>The test asset the command runs on.</summary>
    public TestAsset Asset { get; }

    /// <summary>The project or solution file the command is given.</summary>
    public string ProjectPath { get; }

    /// <summary>The folder the command runs in; the project's folder unless a test changes it.</summary>
    public string WorkingDirectory { get; set; }

    /// <summary>The command's verb and fixed arguments, before the test's own.</summary>
    /// <returns>For example ["build", project].</returns>
    protected abstract IEnumerable<string> FixedArguments();

    /// <summary>Runs the command with more arguments.</summary>
    /// <param name="arguments">The test's arguments (for example "-c", "Release", "-r", "linux-x64").</param>
    /// <returns>The command's result, which the assertions check.</returns>
    /// <exception cref="System.ComponentModel.Win32Exception">dotnet could not be started.</exception>
    public CommandResult Execute(params string[] arguments) => Sdk.DotnetIn(WorkingDirectory, [.. FixedArguments(), .. arguments]);
}

/// <summary><c>dotnet build</c> of a test asset's project (dotnet/sdk's BuildCommand).</summary>
/// <param name="sdk">The SDK under test.</param>
/// <param name="asset">The test's copy.</param>
/// <param name="relativeProject">Another project or solution of the copy, relative to its project folder, or null.</param>
public sealed class BuildCommand(SdkUnderTest sdk, TestAsset asset, string? relativeProject = null) : SdkCommand(sdk, asset, relativeProject)
{
    /// <inheritdoc />
    protected override IEnumerable<string> FixedArguments() => ["build", ProjectPath];
}

/// <summary>
/// MSBuild's Rebuild target with restore, <c>dotnet msbuild -restore -t:Rebuild</c>
/// (dotnet/sdk's RebuildCommand): clean, then build, in one invocation.
/// </summary>
/// <param name="sdk">The SDK under test.</param>
/// <param name="asset">The test's copy.</param>
/// <param name="relativeProject">Another project or solution of the copy, or null.</param>
public sealed class RebuildCommand(SdkUnderTest sdk, TestAsset asset, string? relativeProject = null) : SdkCommand(sdk, asset, relativeProject)
{
    /// <inheritdoc />
    protected override IEnumerable<string> FixedArguments() => ["msbuild", ProjectPath, "-restore", "-t:Rebuild"];
}

/// <summary><c>dotnet clean</c> (dotnet/sdk's CleanCommand).</summary>
/// <param name="sdk">The SDK under test.</param>
/// <param name="asset">The test's copy.</param>
/// <param name="relativeProject">Another project or solution of the copy, or null.</param>
public sealed class CleanCommand(SdkUnderTest sdk, TestAsset asset, string? relativeProject = null) : SdkCommand(sdk, asset, relativeProject)
{
    /// <inheritdoc />
    protected override IEnumerable<string> FixedArguments() => ["clean", ProjectPath];
}

/// <summary><c>dotnet restore</c> (dotnet/sdk's RestoreCommand).</summary>
/// <param name="sdk">The SDK under test.</param>
/// <param name="asset">The test's copy.</param>
/// <param name="relativeProject">Another project or solution of the copy, or null.</param>
public sealed class RestoreCommand(SdkUnderTest sdk, TestAsset asset, string? relativeProject = null) : SdkCommand(sdk, asset, relativeProject)
{
    /// <inheritdoc />
    protected override IEnumerable<string> FixedArguments() => ["restore", ProjectPath];
}

/// <summary><c>dotnet publish</c> (dotnet/sdk's PublishCommand).</summary>
/// <param name="sdk">The SDK under test.</param>
/// <param name="asset">The test's copy.</param>
/// <param name="relativeProject">Another project or solution of the copy, or null.</param>
public sealed class PublishCommand(SdkUnderTest sdk, TestAsset asset, string? relativeProject = null) : SdkCommand(sdk, asset, relativeProject)
{
    /// <inheritdoc />
    protected override IEnumerable<string> FixedArguments() => ["publish", ProjectPath];
}

/// <summary><c>dotnet pack</c> (dotnet/sdk's PackCommand).</summary>
/// <param name="sdk">The SDK under test.</param>
/// <param name="asset">The test's copy.</param>
/// <param name="relativeProject">Another project or solution of the copy, or null.</param>
public sealed class PackCommand(SdkUnderTest sdk, TestAsset asset, string? relativeProject = null) : SdkCommand(sdk, asset, relativeProject)
{
    /// <inheritdoc />
    protected override IEnumerable<string> FixedArguments() => ["pack", ProjectPath];
}

/// <summary>
/// Reads a property or an item of the evaluated project, as dotnet/sdk's GetValuesCommand does,
/// through MSBuild's own <c>-getProperty</c> and <c>-getItem</c> (MSBuild 17.8 and later): no
/// target runs, so nothing is assembled or linked.
/// </summary>
/// <remarks>
/// It restores first by default (<c>-restore</c>), as every real build does, because some of
/// the SDK's properties come from the restored packages (the toolchain's folder). A test of
/// pure defaults can turn that off with <see cref="Restore"/>.
/// </remarks>
public sealed class GetValuesCommand : SdkCommand
{
    /// <summary>Whether the command reads a property or an item.</summary>
    public enum ValueType
    {
        /// <summary>A property: its value, split at semicolons.</summary>
        Property,

        /// <summary>An item type: each item's identity and metadata.</summary>
        Item,
    }

    /// <summary>The property or item type to read.</summary>
    private readonly string _name;

    /// <summary>Whether <see cref="_name"/> is a property or an item type.</summary>
    private readonly ValueType _type;

    /// <summary>Prepares the read of one property or item type.</summary>
    /// <param name="sdk">The SDK under test.</param>
    /// <param name="asset">The test's copy.</param>
    /// <param name="name">The property or item type.</param>
    /// <param name="type">Which of the two it is.</param>
    /// <param name="relativeProject">Another project of the copy, or null.</param>
    /// <exception cref="InvalidOperationException">No project was named and the asset has no single main project.</exception>
    public GetValuesCommand(SdkUnderTest sdk, TestAsset asset, string name, ValueType type = ValueType.Property, string? relativeProject = null)
        : base(sdk, asset, relativeProject)
    {
        _name = name;
        _type = type;
    }

    /// <summary>Whether to restore before evaluating (true by default, as a build does).</summary>
    public bool Restore { get; set; } = true;

    /// <inheritdoc />
    protected override IEnumerable<string> FixedArguments()
    {
        var arguments = new List<string> { "msbuild", ProjectPath };
        if (Restore)
        {
            arguments.Add("-restore");
        }

        arguments.Add(_type == ValueType.Property ? $"-getProperty:{_name}" : $"-getItem:{_name}");
        return arguments;
    }

    /// <summary>Evaluates the project and returns the property's value, split at semicolons.</summary>
    /// <param name="arguments">More arguments, such as "-p:Configuration=Release" or "-p:TargetFramework=libc".</param>
    /// <returns>The value's non-empty parts, trimmed (an empty list for an empty property).</returns>
    /// <exception cref="Xunit.Sdk.XunitException">The evaluation failed (the assertion message holds MSBuild's output).</exception>
    /// <exception cref="InvalidOperationException">This command reads an item type, not a property.</exception>
    public IReadOnlyList<string> GetValues(params string[] arguments)
    {
        if (_type != ValueType.Property)
        {
            throw new InvalidOperationException($"{_name} is read as an item: use GetItems");
        }

        CommandResult result = Execute(arguments).ShouldPass();
        // With -getProperty alone, MSBuild prints the bare value and nothing else; the restore
        // that -restore runs first logs nothing at this verbosity. The value is the last line.
        string value = result.StdOut.TrimEnd('\r', '\n').Split('\n').LastOrDefault()?.TrimEnd('\r') ?? "";
        return value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>Evaluates the project and returns each item of the type, with its metadata.</summary>
    /// <param name="arguments">More arguments, such as "-p:TargetFramework=libc".</param>
    /// <returns>Each item's metadata by name; "Identity" is the item itself.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">The evaluation failed.</exception>
    /// <exception cref="InvalidOperationException">This command reads a property, not an item type.</exception>
    /// <exception cref="JsonException">MSBuild printed something other than its JSON.</exception>
    public IReadOnlyList<IReadOnlyDictionary<string, string>> GetItems(params string[] arguments)
    {
        if (_type != ValueType.Item)
        {
            throw new InvalidOperationException($"{_name} is read as a property: use GetValues");
        }

        CommandResult result = Execute(arguments).ShouldPass();
        // -getItem prints {"Items": {"<type>": [{"Identity": ..., "<metadata>": ...}, ...]}}.
        string json = result.StdOut[result.StdOut.IndexOf('{')..];
        using JsonDocument document = JsonDocument.Parse(json);
        var items = new List<IReadOnlyDictionary<string, string>>();
        if (document.RootElement.GetProperty("Items").TryGetProperty(_name, out JsonElement list))
        {
            foreach (JsonElement item in list.EnumerateArray())
            {
                items.Add(item.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "", StringComparer.OrdinalIgnoreCase));
            }
        }

        return items;
    }
}
