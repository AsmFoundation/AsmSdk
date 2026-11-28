namespace Chain.Level3

/// Level 3 of the F# chain: one call through the level-2 package, which calls the asm code.
type Api =
    /// a + b, computed by the asm library two packages down.
    static member Add(a: int, b: int) : int = Chain.Wrap.Adder.Add(a, b)
