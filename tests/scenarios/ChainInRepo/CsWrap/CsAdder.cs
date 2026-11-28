namespace Chain.CsWrap;

/// <summary>Level 2 of the in-repository chain, in C#: the public API over the bindings the SDK generates from the referenced asm project.</summary>
public static class CsAdder
{
    /// <summary>a + b, computed by the asm library chainadd.</summary>
    /// <param name="a">The first addend.</param>
    /// <param name="b">The second addend.</param>
    /// <returns>The sum.</returns>
    public static int Add(int a, int b) => Chainadd.Add.AddInts(a, b);
}
