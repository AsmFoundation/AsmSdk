namespace AsmFoundation.Generated;

/// <summary>What the package's own part (AsmInside.cs) expects of the generated code of a project. Nothing runs here, so nobody asks for it.</summary>
/// <remarks>No other assembly sees it, as with all types of that part. The tests of that part compile both files themselves.</remarks>
[Microsoft.CodeAnalysis.Embedded]
internal static class AsmImage
{
    /// <summary>The function that does nothing.</summary>
    internal const nint Nothing = 0;
    /// <summary>Its key.</summary>
    internal const ulong Key = 0;
    /// <summary>The stamp of a finished program.</summary>
    internal static ReadOnlySpan<byte> Stamp => default;
}
