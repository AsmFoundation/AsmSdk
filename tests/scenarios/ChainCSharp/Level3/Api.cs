namespace Chain.Level3;

/// <summary>Level 3 of the C# chain: one call through the level-2 package, which calls the asm code.</summary>
public static class Api
{
    /// <summary>a + b, computed by the asm library two packages down.</summary>
    /// <param name="a">The first addend.</param>
    /// <param name="b">The second addend.</param>
    /// <returns>The sum.</returns>
    public static int Add(int a, int b) => Chain.Wrap.Adder.Add(a, b);
}
