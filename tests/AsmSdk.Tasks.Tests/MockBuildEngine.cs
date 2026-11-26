using System.Collections;
using Microsoft.Build.Framework;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// The build engine a task logs to in these tests, mirroring dotnet/sdk's MockBuildEngine
/// (Microsoft.NET.Build.Tasks.Tests/Mocks/MockBuildEngine.cs): it keeps every error, warning
/// and message, so a test can check what a task said and with which code.
/// </summary>
/// <remarks>
/// IBuildEngine4, the newest of the interfaces the tasks' TaskLoggingHelper may look for, with
/// the capabilities a build would offer reduced to their simplest answers: no project
/// builds (the tasks under test start none), no other nodes, task objects kept in memory.
/// </remarks>
internal sealed class MockBuildEngine : IBuildEngine4
{
    /// <summary>Objects registered with <see cref="RegisterTaskObject"/>, by key.</summary>
    private readonly Dictionary<object, object> _taskObjects = [];

    /// <summary>Every error the task logged, in order.</summary>
    public List<BuildErrorEventArgs> Errors { get; } = [];

    /// <summary>Every warning the task logged, in order.</summary>
    public List<BuildWarningEventArgs> Warnings { get; } = [];

    /// <summary>Every message the task logged, in order.</summary>
    public List<BuildMessageEventArgs> Messages { get; } = [];

    /// <summary>Every custom event the task logged, in order.</summary>
    public List<CustomBuildEventArgs> CustomEvents { get; } = [];

    /// <inheritdoc />
    public bool ContinueOnError => false;

    /// <inheritdoc />
    public int LineNumberOfTaskNode => 0;

    /// <inheritdoc />
    public int ColumnNumberOfTaskNode => 0;

    /// <inheritdoc />
    public string ProjectFileOfTaskNode => "test.asmproj";

    /// <inheritdoc />
    public bool IsRunningMultipleNodes => false;

    /// <inheritdoc />
    public void LogErrorEvent(BuildErrorEventArgs e) => Errors.Add(e);

    /// <inheritdoc />
    public void LogWarningEvent(BuildWarningEventArgs e) => Warnings.Add(e);

    /// <inheritdoc />
    public void LogMessageEvent(BuildMessageEventArgs e) => Messages.Add(e);

    /// <inheritdoc />
    public void LogCustomEvent(CustomBuildEventArgs e) => CustomEvents.Add(e);

    /// <summary>Builds nothing: no task under test starts a project build.</summary>
    /// <param name="projectFileName">Ignored.</param>
    /// <param name="targetNames">Ignored.</param>
    /// <param name="globalProperties">Ignored.</param>
    /// <param name="targetOutputs">Ignored.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always: a task that builds projects needs an end-to-end test.</exception>
    public bool BuildProjectFile(string projectFileName, string[] targetNames, IDictionary globalProperties, IDictionary targetOutputs) =>
        throw new NotSupportedException("The mock engine builds no projects; test this task end to end");

    /// <inheritdoc cref="BuildProjectFile(string, string[], IDictionary, IDictionary)" />
    /// <param name="projectFileName">Ignored.</param>
    /// <param name="targetNames">Ignored.</param>
    /// <param name="globalProperties">Ignored.</param>
    /// <param name="targetOutputs">Ignored.</param>
    /// <param name="toolsVersion">Ignored.</param>
    public bool BuildProjectFile(string projectFileName, string[] targetNames, IDictionary globalProperties, IDictionary targetOutputs, string toolsVersion) =>
        throw new NotSupportedException("The mock engine builds no projects; test this task end to end");

    /// <inheritdoc cref="BuildProjectFile(string, string[], IDictionary, IDictionary)" />
    /// <param name="projectFileNames">Ignored.</param>
    /// <param name="targetNames">Ignored.</param>
    /// <param name="globalProperties">Ignored.</param>
    /// <param name="targetOutputsPerProject">Ignored.</param>
    /// <param name="toolsVersion">Ignored.</param>
    /// <param name="useResultsCache">Ignored.</param>
    /// <param name="unloadProjectsOnCompletion">Ignored.</param>
    public bool BuildProjectFilesInParallel(string[] projectFileNames, string[] targetNames, IDictionary[] globalProperties, IDictionary[] targetOutputsPerProject, string[] toolsVersion, bool useResultsCache, bool unloadProjectsOnCompletion) =>
        throw new NotSupportedException("The mock engine builds no projects; test this task end to end");

    /// <inheritdoc cref="BuildProjectFile(string, string[], IDictionary, IDictionary)" />
    /// <param name="projectFileNames">Ignored.</param>
    /// <param name="targetNames">Ignored.</param>
    /// <param name="globalProperties">Ignored.</param>
    /// <param name="removeGlobalProperties">Ignored.</param>
    /// <param name="toolsVersion">Ignored.</param>
    /// <param name="returnTargetOutputs">Ignored.</param>
    public BuildEngineResult BuildProjectFilesInParallel(string[] projectFileNames, string[] targetNames, IDictionary[] globalProperties, IList<string>[] removeGlobalProperties, string[] toolsVersion, bool returnTargetOutputs) =>
        throw new NotSupportedException("The mock engine builds no projects; test this task end to end");

    /// <summary>Nothing to give up: the mock engine runs one task at a time.</summary>
    public void Yield()
    {
    }

    /// <summary>Nothing to take back (see <see cref="Yield"/>).</summary>
    public void Reacquire()
    {
    }

    /// <summary>Keeps an object for later tasks, as the engine's cache would for the build's lifetime.</summary>
    /// <param name="key">The object's key.</param>
    /// <param name="obj">The object.</param>
    /// <param name="lifetime">Ignored: the mock's cache lives as long as the mock.</param>
    /// <param name="allowEarlyCollection">Ignored.</param>
    public void RegisterTaskObject(object key, object obj, RegisteredTaskObjectLifetime lifetime, bool allowEarlyCollection) =>
        _taskObjects[key] = obj;

    /// <summary>An object registered under a key.</summary>
    /// <param name="key">The key.</param>
    /// <param name="lifetime">Ignored.</param>
    /// <returns>The object, or null when none is registered.</returns>
    public object? GetRegisteredTaskObject(object key, RegisteredTaskObjectLifetime lifetime) =>
        _taskObjects.GetValueOrDefault(key);

    /// <summary>Removes a registered object.</summary>
    /// <param name="key">The key.</param>
    /// <param name="lifetime">Ignored.</param>
    /// <returns>The object, or null when none was registered.</returns>
    public object? UnregisterTaskObject(object key, RegisteredTaskObjectLifetime lifetime) =>
        _taskObjects.Remove(key, out object? obj) ? obj : null;
}
