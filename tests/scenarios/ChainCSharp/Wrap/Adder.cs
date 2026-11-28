namespace Chain.Wrap;

/// <summary>Level 2 of the C# chain: the public API over the asm package's generated, internal bindings.</summary>
public static class Adder
{
    /// <summary>a + b, computed by the asm library chainadd.</summary>
    /// <param name="a">The first addend.</param>
    /// <param name="b">The second addend.</param>
    /// <returns>The sum, as the asm code computes it.</returns>
    public static int Add(int a, int b) => Chainadd.Add.AddInts(a, b);
}
