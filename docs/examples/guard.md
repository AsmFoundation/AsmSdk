# Guard: catch a lost register in a test

These eleven functions count a byte in a buffer, and all eleven return the right number. Even so,
most of them break the program that calls them. An ordinary test cannot see that, because it looks
at the result and at nothing else. This one also looks at the registers. Choose a function to see its
mistake.

<figure class="ex-shot ex-live ex-guard">
<div class="ex-stage">
<img src="media/guard.png" width="1200" height="685" alt="A list of eleven functions in a terminal. Each counted 59, which is right. Nine are marked CAUGHT, with a sentence that names the mistake, such as: rbx came back changed">
<div class="ex-suspects" hidden>
<ul></ul>
<div>
<p class="ex-about"></p>
<pre class="ex-listing"></pre>
<p class="ex-says" role="status"></p>
</div>
</div>
</div>
<div class="wasm-demo-bar" hidden>
<span class="wasm-demo-numbers ex-numbers"></span>
<span class="wasm-demo-controls"><button type="button" data-system="windows">Windows x64</button><button type="button" data-system="linux">Linux x64</button></span>
</div>
<figcaption>What the test said on both systems. <code>COUNT</code> is the loop that they share, and it is right.</figcaption>
</figure>
<script type="module" src="media/guard/guard.js"></script>

To run it yourself, in the repository's `samples` folder ([how to get it](index.md#running-them)):

```sh
dotnet run --project Guard/Check
```

On Linux and macOS the same functions get another list. Losing `xmm6` or `rsi` is allowed there, and
borrowing the stack is not. This is how a mistake passes on the machine where it was written and
fails on the next one.

| What a function may not do | Windows x64 | Linux and macOS x64 | ARM64 |
|---|---|---|---|
| lose a general register | `rbx` `rbp` `rsi` `rdi` `r12` to `r15` | `rbx` `rbp` `r12` to `r15` | `x19` to `x29` |
| lose a vector register | `xmm6` to `xmm15` | none | `d8` to `d15` |
| write to its caller's stack | beyond the first 32 bytes | at all | at all |
| leave the direction flag set | yes | yes | no such flag |
| change how floats round | yes | yes | yes |
| leave `ymm` or MMX registers in use | yes | yes | none there |
| read past the end of its data | yes | yes | yes |
| trust the bits above a narrow argument | yes | yes | yes, except on a Mac |

One of these does no harm to results. After a function that leaves `ymm` registers in use, older
processors run the caller's next SSE instructions more slowly.

## In your own tests

Reference [`Guard/Check`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Guard/Check) and
your own library from a test project, and write one more test for each function:

```csharp
[Fact]
public unsafe void Sum_keeps_the_rules()
{
    nint sum = NativeLibrary.GetExport(NativeLibrary.Load("mylib", typeof(SumTests).Assembly, null), "sum");
    int[] numbers = [1, 2, 3];
    fixed (int* p = numbers)
    {
        (ulong result, IReadOnlyList<string> broken) = AbiGuard.Call(sum, (ulong)p, 3);
        Assert.Equal(6ul, result);
        Assert.Empty(broken);
    }
}
```

`AbiGuard.ReadsPastTheEnd("mylib", "sum")` answers the other question: whether the function touches
memory behind its data. It works for functions whose first two arguments are the data and its length in
bytes.

[`Guard/Guard.Tests`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Guard/Guard.Tests) is
such a test project. `dotnet test --project Guard/Guard.Tests` runs it.

## How it sees registers

C# cannot say what a register holds. So one function of the guard is assembly. `guard_call` gives
every protected register a value that nobody would write by accident, calls the function, and looks
again:

```nasm
    mov     rbx, CANARY + 0
    mov     rbp, CANARY + 1
    mov     r12, CANARY + 4
    mov     r13, CANARY + 5
    mov     r14, CANARY + 6
    mov     r15, CANARY + 7
    call    r11

    ; What the function left behind, taken down before this code disturbs it.
    mov     r11, [report]
    mov     [r11 + guard_report.result], rax
    mov     [r11 + guard_report.after + 0], rbx
    mov     [r11 + guard_report.after + 8], rbp
```

The report is a `STRUCT` in the source, so C# gets it as a struct too, and turns it into the
sentences above.

Reading past the end needs another trick. The data is placed so that it ends where a page begins that
nobody may read. One byte too many then ends the process, so the call happens in a process of its
own.

## Not making the mistake at all

`FUNCTION` can do the saving. Name the registers you use, and the macro saves the ones that the
current platform protects. `RETURN` restores them:

```nasm
FUNCTION count, 3, rbx, rsi, xmm6
```

The functions in this example leave the list out on purpose. More about it is in
[Writing NASM for AsmSdk](../guide/writing-nasm.md).

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs)
on five build machines, x64 and ARM64. On each, the guard has to name exactly the mistakes that count
there, and find nothing wrong with the function that has none, nor with one that the C# compiler
made.

The two lists at the top of this page are the program's output on Windows and Linux. A test compares them with what
it prints there now ([`ExampleGalleryTests.Pages`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Pages.cs)).
