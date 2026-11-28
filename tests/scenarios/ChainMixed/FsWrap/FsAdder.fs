namespace Chain.FsWrap

open System.Runtime.InteropServices

/// The asm library's export, declared here: the package's generated bindings reach C# only.
module internal Native =
    [<DllImport("chainadd", EntryPoint = "add_ints", ExactSpelling = true)>]
    extern int addInts(int a, int b)

/// Level 2 of the mixed chain, in F#: the public API over the asm library.
type FsAdder =
    /// a + b, computed by the asm library chainadd.
    static member Add(a: int, b: int) : int = Native.addInts (a, b)
