// Every call below goes through ApiProto's F# baseline (the namespace Apiproto, a module per
// .asm file), written by the SDK from ApiProto's PROTO lines. FS0009: the fixed array below.
#nowarn "9"

module Program

open System
open System.Globalization
open System.Runtime.InteropServices

/// The callback apply calls through its int32_t (*op)(int32_t, int32_t): F# has no unmanaged
/// function pointer type, so the baseline takes a nativeint, and a delegate's pointer is one.
type BinaryOp = delegate of int32 * int32 -> int32

/// <summary>Calls each of ApiProto's six functions and prints one line per function.</summary>
/// <param name="_">The command line (unused).</param>
/// <returns>0.</returns>
[<EntryPoint>]
let main _ =
    Console.WriteLine("add_ints " + string (Apiproto.Add.AddInts(40, 2)))
    Console.WriteLine("answer " + string (Apiproto.AnswerAsm.Answer()))
    Console.WriteLine("halve " + Apiproto.HalveAsm.Halve(5.0).ToString(CultureInfo.InvariantCulture))
    // A const char* parameter is a string, marshalled to UTF-8 by the runtime.
    Console.WriteLine("name_length " + string (Apiproto.Strings.NameLength("hello")))
    // No span overload in F#: the array is pinned here and passed with its length.
    let bytes = [| 1uy; 2uy; 3uy; 4uy |]
    use data = fixed bytes
    Console.WriteLine("sum_bytes " + string (Apiproto.Simd.Sum.SumBytes(data, unativeint bytes.Length)))
    let add = BinaryOp(fun a b -> a + b)
    Console.WriteLine("apply " + string (Apiproto.Callback.Apply(Marshal.GetFunctionPointerForDelegate(add), 40, 2)))
    // The delegate must outlive the native call that uses its pointer.
    GC.KeepAlive(add)
    0
