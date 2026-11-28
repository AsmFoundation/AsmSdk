namespace Chain.Level3;

/// <summary>Level 3 of the in-repository chain: one call through the C# wrapper and one through the F# wrapper.</summary>
public static class Level3Api
{
    /// <summary>2 (a + b): the C# path plus the F# path, both into the asm library.</summary>
    /// <param name="a">The first addend.</param>
    /// <param name="b">The second addend.</param>
    /// <returns>Twice the sum.</returns>
    public static int Sum(int a, int b) => Chain.CsWrap.CsAdder.Add(a, b) + Chain.FsWrap.FsAdder.Add(a, b);
}
