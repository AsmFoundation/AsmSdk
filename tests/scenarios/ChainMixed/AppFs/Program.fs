// The F# app of the mixed chain: 84 is 42 through the C# wrapper plus 42 through the F# one.
[<EntryPoint>]
let main _ =
    let sum = Chain.Level3.Level3Api.Sum(40, 2)
    printfn "fs app: chain: %d" sum
    if sum = 84 then 0 else 1
