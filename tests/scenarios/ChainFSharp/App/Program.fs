// The app at the top of the F# chain: prints what the asm code three packages down computes, and
// exits with 0 when it is right.
[<EntryPoint>]
let main _ =
    let sum = Chain.Level3.Api.Add(40, 2)
    printfn "chain: %d" sum
    if sum = 42 then 0 else 1
