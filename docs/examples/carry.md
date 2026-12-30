# Carry: assembly between two lines of C#

> [!NOTE]
> Not released yet: the package comes with the next release.

When two large numbers are added, each part may leave something to carry into the next. A processor has a flag for
that, and C# has no word for it. So a loop of six instructions stands between two lines of C# here, and numbers of a
hundred thousand digits are added in less than half the time. Follow the carry through it:

<figure class="ex-shot ex-live ex-carry">
<div class="ex-stage">
<img src="media/carry.png" width="1200" height="675" alt="A terminal: Fibonacci number 500,000 has 104,494 digits. Assembly takes 0.52 seconds, C# with UInt128 1.27, C# with ulong 1.87, BigInteger 2.06, each with a bar">
<div class="ex-adder" hidden>
<pre class="ex-listing"></pre>
<div class="ex-parts">
<table aria-label="The two numbers"></table>
<dl></dl>
<p class="ex-says"></p>
</div>
</div>
</div>
<div class="wasm-demo-bar" hidden>
<span class="wasm-demo-numbers ex-numbers"></span>
<span class="wasm-demo-controls"><button type="button" data-cpu="x64">x64, as written</button><button type="button" data-cpu="arm64">ARM64, translated</button><button type="button" data-do="step">Step</button><button type="button" data-do="play">Play</button></span>
</div>
<figcaption>Shown with parts of 16 bits. On your computer each has 64, and a number of a hundred thousand digits has 5,424 of them.</figcaption>
</figure>
<script type="module" src="media/carry/carry.js"></script>

In the repository's `samples` folder ([how to get it](index.md#running-them)):

```sh
cd Carry
dotnet run carry.cs
```

It makes the 500,000th Fibonacci number, which is the sum of the two before it, and so on down to the first. That
takes half a million additions, and the program does them in four ways. On an Intel Core i9-13900K:

| Way | Time |
|---|---|
| assembly | 0.52 s |
| C# with `UInt128`, which has room for the carry | 1.27 s |
| C# with `ulong`: a sum that is smaller than one of its parts has lost a carry | 1.87 s |
| `BigInteger` | 2.06 s |

`dotnet run carry.cs -- 1000000` makes another one. All four ways have to give the same digits, or the program
says so.

## The text and the C# around it

```csharp
static unsafe ulong Add(ulong* to, ulong* from, nint count)
{
    ulong carry = 0;
    asm = """
                clc                             ; nothing to carry yet
        .next:  mov     rax, [from]
                adc     [to], rax               ; to += from, with the carry of the part before
                lea     from, [from + 8]
                lea     to, [to + 8]
                dec     count
                jnz     .next
                adc     carry, 0                ; what is left behind the last part
        """;
    return carry;
}
```

`to`, `from`, `count` and `carry` are C#'s variables. .NET has them in registers, and the text gets those registers.
`rax` is the text's own.

- **The loop is inside the text.** The carry flag lives from one instruction to the next, but not from one text to the
  next: C# has work to do in between, and that changes the flags.
- **`lea` and `dec` are there for the flag.** `add` would do the same and set the carry flag anew. `lea` sets no flags at
  all, and `dec` all but this one.

## The same text on ARM64

The page above shows both. The program has one text, and the build makes this of it for ARM64:

```text
        cmn     wzr, wzr
    next:
        ldr     x8, [from]
        ldr     x16, [to]
        adcs    x16, x16, x8
        str     x16, [to]
        add     from, from, #8
        add     to, to, #8
        sub     count, count, #1
        cbnz    count, next
        cinc    carry, carry, hs
```

ARM64 cannot add to memory, so one instruction became three. It has no `dec` that keeps the carry, and needs none: `sub`
without an `s` sets no flags. The two `lea` are plain additions there. In the editor a light bulb writes this down as
`asm.arm64`, for whoever wants to go on by hand.

## How it is checked

The example runs with every change on Windows and Linux with x64 and ARM64, and on a Mac: all four ways have to agree, and the
digits have to be those that are known. The two lists on this page are compared with the example's own text, and with
what the package makes of it.

More about assembly inside C# is in [the guide](../guide/inline-assembly.md).
