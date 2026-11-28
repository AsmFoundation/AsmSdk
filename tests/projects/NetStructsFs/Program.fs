// Every struct below is in ApiStruct's F# baseline (the namespace Apistruct, written by the SDK
// from its STRUCT lines), and every call goes through a binding of it. The asm code reads (and
// point_set writes) each field at the offset the SDK gave it; the numbers come out right only
// where F# lays each field at the same offset. FS0009 and FS0051: native pointers and &&.
#nowarn "9" "51"

module Program

open System
open System.Runtime.InteropServices
open Microsoft.FSharp.NativeInterop

/// The callback the asm code calls through sorter.cmp (a nativeint in F#: a delegate's pointer).
type BinaryOp = delegate of int32 * int32 -> int32

/// <summary>Fills each struct, has the asm code read it, and prints what it computed.</summary>
/// <param name="_">The command line (unused).</param>
/// <returns>0.</returns>
[<EntryPoint>]
let main _ =
    // A struct holding two structs by value: rect.max + point.y is offset 12.
    let mutable rect = Apistruct.Rect()
    let mutable low = Apistruct.Point()
    low.X <- 1
    low.Y <- 2
    let mutable high = Apistruct.Point()
    high.X <- 4
    high.Y <- 7
    rect.Min <- low
    rect.Max <- high
    Console.WriteLine("rect_area " + string (Apistruct.Shapes.RectArea(&&rect)))

    // Written by the asm code, read here.
    let mutable point = Apistruct.Point()
    Apistruct.Shapes.PointSet(&&point, 40, 2)
    Console.WriteLine("point_set " + string point.X + " " + string point.Y)

    // An array as one field per element, and a bool: 1 + ... + 8 + 100 + 7 + 1.
    let mutable hash = Apistruct.HashState()
    hash.H0 <- 1u
    hash.H1 <- 2u
    hash.H2 <- 3u
    hash.H3 <- 4u
    hash.H4 <- 5u
    hash.H5 <- 6u
    hash.H6 <- 7u
    hash.H7 <- 8u
    hash.Length <- 100UL
    hash.Block63 <- 7uy
    hash.Final <- true
    Console.WriteLine("state_sum " + string (Apistruct.Kinds.StateSum(&&hash)))

    // A function pointer field, called by the asm code: 40 + 2.
    let add = BinaryOp(fun a b -> a + b)
    let mutable sorter = Apistruct.Sorter()
    sorter.Cmp <- Marshal.GetFunctionPointerForDelegate(add)
    sorter.Next <- &&sorter
    Console.WriteLine("sorter_call " + string (Apistruct.Kinds.SorterCall(&&sorter, 40, 2)))
    GC.KeepAlive(add)

    // A bool, a pointer after padding, a char: 30 + 6 + 5 + 1.
    let data = NativePtr.stackalloc<byte> 1
    NativePtr.write data 5uy
    let mutable mixed = Apistruct.Mixed()
    mixed.Flag <- true
    mixed.Data <- data
    mixed.Count <- 30u
    mixed.Tail <- 6us
    mixed.Tag <- 1uy
    Console.WriteLine("mixed_get " + string (Apistruct.Kinds.MixedGet(&&mixed)))

    // The asm code's size constants next to F#'s sizeof, struct by struct.
    let sizes = NativePtr.stackalloc<unativeint> 5
    let count = int (Apistruct.Kinds.StructSizes(sizes))
    let fsharp = [| sizeof<Apistruct.Point>; sizeof<Apistruct.Rect>; sizeof<Apistruct.HashState>; sizeof<Apistruct.Sorter>; sizeof<Apistruct.Mixed> |]
    Console.WriteLine("sizes " + String.Join(" ", [| for i in 0 .. count - 1 -> string (NativePtr.get sizes i) + "=" + string fsharp.[i] |]))
    0
