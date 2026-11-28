namespace Chain.Wrap

/// Level 2 of the F# chain: the public API over the asm package's F# bindings, which the package
/// carries (contentFiles/fs/net7.0/AsmBindings/chainadd.fs.pp) and its targets compile before
/// this file: the module Chainadd.Add, the same names as the C# bindings.
type Adder =
    /// a + b, computed by the asm library chainadd.
    static member Add(a: int, b: int) : int = Chainadd.Add.AddInts(a, b)
