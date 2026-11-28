namespace Chain.CsWrap;

/// <summary>Level 2 of the mixed chain, in C#: the public API over the asm package's generated bindings.</summary>
public static class CsAdder
{
    /// <summary>a + b, computed by the asm library chainadd.</summary>
    /// <param name="a">The first addend.</param>
    /// <param name="b">The second addend.</param>
    /// <returns>The sum.</returns>
    public static int Add(int a, int b) => Chainadd.Add.AddInts(a, b);
}
