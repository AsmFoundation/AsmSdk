# Tracer: see where every number goes

Sixteen numbers go into a sorting routine on the left. Each ribbon is the way that one of them takes
through the registers of the processor. One digit of this routine is wrong: four ribbons end, and the
tracer names the line that wrote over them.

<figure class="ex-shot">
<iframe src="media/tracer-slip.html" title="Sixteen colored ribbons run from left to right through seven registers. Four of them end at a cross, beside the words: line 49 wrote over 4 numbers" height="770" loading="lazy"></iframe>
<figcaption>Drag the slider to walk through the run, and click a number to follow it alone. This is one of the two pages that the tracer writes, <code>slip.html</code>.</figcaption>
</figure>

To trace it yourself, in the repository's `samples` folder ([how to get it](index.md#running-them)):

```sh
dotnet run --project Tracer/App
```

In the terminal it says the same in words:

```text
sort: 136 instructions, 16 of 16 numbers arrived: sort.html
slip: 136 instructions, 12 of 16 numbers arrived: slip.html
      line 49: WEAVE xmm0, xmm2, xmm5, qdq wrote over 655, 968, 599, 460, at movdqa xmm5, xmm0
```

The two routines differ in one digit:

```diff
     WEAVE   xmm2, xmm3, xmm5, dq
-    WEAVE   xmm0, xmm2, xmm1, qdq
+    WEAVE   xmm0, xmm2, xmm5, qdq
     WEAVE   xmm4, xmm5, xmm3, qdq
```

An ordinary test only says that the result is wrong. This is the picture of the right version:

<figure class="ex-shot">
<iframe src="media/tracer-sort.html" title="The same picture for the right version. All sixteen ribbons arrive on the right, in rising order" height="770" loading="lazy"></iframe>
</figure>

## In your own tests

Reference [`Tracer/App`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Tracer/App) and your own
library from a test project. A failing test then leaves a picture behind:

```csharp
[Fact]
public void Transpose_loses_no_number()
{
    Trace trace = Trace.Of("MyLib", "transpose", [.. Enumerable.Range(1, 16)]);
    if (trace.Mistakes.Count > 0) trace.Save("transpose.html");
    Assert.Empty(trace.Mistakes);
}
```

To name your source lines, the tracer reads the listing that NASM can write. Ask for it in your library's
project:

```xml
<AsmFlags>-l obj/MyLib.$(RuntimeIdentifier).lst</AsmFlags>
```

And let it travel with the tests:

```xml
<None Include="../MyLib/obj/MyLib.win-x64.lst;../MyLib/obj/MyLib.linux-x64.lst"
      LinkBase="listings" CopyToOutputDirectory="PreserveNewest" />
```

It is made for functions that move numbers: sorting, transposing, packing. It knows a number by its
value, so the numbers have to differ, and it follows 32-bit ones through memory and the `xmm` registers.

## How a program steps through itself

A processor can stop after every instruction, when a flag asks for it. Debuggers use this flag from
outside. Here a library sets it and calls the function:

```nasm
    pushfq
    or      qword [rsp], TRAP_FLAG
    popfq                               ; from here on: one stop after every instruction, this call included
    call    rbx
```

After each instruction the operating system calls the library back, on Windows as an exception and on
Linux as a signal. The library copies the registers into a list and lets the function go on. So the
function itself needs no change, and 136 instructions take less than a millisecond.

C# reads the list afterwards. For each number it goes back from the end, one instruction at a time, and
finds the place that the number came from.

[`tracer.asm`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Tracer/Tracer/tracer.asm) has
185 lines without its comments. It runs on x64, on Windows and Linux. An ARM64 program cannot set such a
flag for itself.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Tracer.cs)
on x64 Windows and Linux:

- **The line it names** has to be the only line in which the two sources differ.
- **What it saw** has to be what the processor does. A check works out in C# what each instruction makes of
  the registers before it, and the tracer's next record must hold exactly that.
- **The routine without the mistake** sorts every pattern of zeros and ones, 65,536 of them. A routine of
  this kind that does so sorts everything.

On Linux, gdb stepped through the same routine once, and saw the same numbers in the `xmm` registers.
