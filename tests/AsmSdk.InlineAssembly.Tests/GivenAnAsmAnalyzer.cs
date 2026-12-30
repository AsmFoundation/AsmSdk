namespace AsmSdk.InlineAssembly.Tests;

/// <summary>The checks that mark a mistake while it is typed, and stop the build at the same place.</summary>
public sealed class GivenAnAsmAnalyzer
{
    /// <summary>The names of all cases.</summary>
    public static TheoryData<string> Names => [.. AnalyzerCases.All.Select(c => c.Name)];

    /// <summary>Every planted mistake is marked where it is, and nothing else is.</summary>
    /// <param name="name">The case.</param>
    /// <returns>A task that fails with both lists.</returns>
    [Theory]
    [MemberData(nameof(Names))]
    public Task It_marks_the_mistakes_and_nothing_else(string name) => Harness.Check(AnalyzerCases.All.Single(c => c.Name == name).Text);
}
