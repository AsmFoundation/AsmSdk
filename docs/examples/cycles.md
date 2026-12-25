# Cycles: let C# write the assembly

How long does an instruction take on your processor? This table was measured on it a moment ago, one line
per instruction. You add an instruction by adding a line to a text file. The assembly that times it is
written during the build, by a C# file.

<figure class="ex-shot ex-live ex-cycles">
<div class="ex-stage">
<img src="media/cycles.png" width="1200" height="749" alt="A table in a terminal with 24 instructions. Each has two numbers and two dots on a scale from 0 to 15 cycles: orange when every instruction waits for the one before, green when none waits">
<div class="ex-times" hidden><table><thead><tr><th scope="col">WebAssembly</th><th scope="col">chained</th><th scope="col">alone</th><th class="ex-scale" aria-hidden="true"><div><b>0</b><b>5</b><b>10</b><b>15</b></div></th></tr></thead><tbody></tbody></table></div>
</div>
<div class="wasm-demo-bar" hidden>
<span class="wasm-demo-numbers ex-numbers" role="status"></span>
<span class="wasm-demo-controls"><button type="button">Measure again</button></span>
</div>
<figcaption>Cycles of one core. Orange: each waits for the one before. Green: none waits. On an x64 processor, Chrome makes eight instructions of <code>f32x4.min</code>, and one of <code>f32x4.pmin</code>.</figcaption>
</figure>
<script type="module" src="media/cycles/cycles.js"></script>

A page can only time WebAssembly. On your computer the program times the processor's own instructions. In
the repository's `samples` folder ([how to get it](index.md#running-them)):

```sh
dotnet run --project Cycles/App
```

Each instruction has two numbers. *Chained* is the time until its result can be used, when each one
waits for the one before. *Alone* is its share of the core when none waits. An `imul` takes three
cycles, for example, but a new one can start in every cycle. A loop of independent multiplications is
therefore three times faster than a chain of them.

It needs an x64 processor with AVX2, from 2013 or later.

## Add an instruction

Each line of
[`Cycles/Probes/instructions.txt`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Cycles/Probes/instructions.txt)
has a name and two forms:

```text
popcnt r64            | popcnt rax, rax                     | popcnt {r}, rbx
bswap r64             | bswap rax                           | bswap {r}
```

In the first form the instruction feeds itself. In the second, `{r}` becomes another register in each
copy, so that no copy waits for another. Add a line, run again, and it is in the table.

## The build writes assembly

[`generate.cs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Cycles/Probes/generate.cs)
is one C# file. It turns the 24 lines into 48 loops, about 2,900 instructions that nobody has to type
or keep in step. A target in the project runs it before the assembler:

```xml
<Target Name="GenerateLoops" BeforeTargets="AsmPrepare">
  <MSBuild Projects="$(MSBuildProjectFullPath)" Targets="WriteLoops" RemoveProperties="RuntimeIdentifier;OutputPath;OutDir;PublishDir" />
  <ItemGroup>
    <AsmIncludeDirectory Include="$(BaseIntermediateOutputPath)gen/" />
    <None Include="$(BaseIntermediateOutputPath)gen/loops.inc" />
  </ItemGroup>
</Target>

<Target Name="WriteLoops" Inputs="instructions.txt;generate.cs" Outputs="$(BaseIntermediateOutputPath)gen/loops.inc">
  <MakeDir Directories="$(BaseIntermediateOutputPath)gen" />
  <Exec Command="dotnet run --file generate.cs -- instructions.txt &quot;$(BaseIntermediateOutputPath)gen/loops.inc&quot;" />
</Target>
```

- **`Inputs` and `Outputs`** keep it quiet until the list or the generator changes.
- **The first target** is there because the project builds four platforms side by side, and all of
  them need the same file. Through it, MSBuild runs the generator once and lets the others wait.
- **`--file` is needed.** Beside a project, plain `dotnet run generate.cs` would run the project.

A mistake in the list stops the build at its line, as a mistake in C# would:

```text
instructions.txt(37): error PROBE001: a line is name | chained | on its own
```

Lookup tables, unrolled loops and near-copies of one routine can be made the same way.
[Extending the build](../guide/extending.md#extending-the-build) has the general form.

## How it measures

A processor's time stamp counter ticks at a fixed rate, while the core's own clock rises and falls.
Its number alone therefore says nothing about cycles. The program also times a chain of `add`
instructions, which take one cycle each, right before and right after every measurement. That chain is
its clock.

When the two readings of the clock differ by more than half a percent, something interrupted, and the
measurement is thrown away. What is left goes into a median of 41. The whole table takes about half a
second, even while other programs are busy.

## In this page

The table at the top has [a list of its own](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Cycles/Page/instructions.txt), and
[another C# file](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Cycles/Page/generate.cs) writes 48 WebAssembly functions from it. A page cannot read
the time stamp counter. It takes the time in milliseconds and compares it with a chain of additions in the same
way.

Your browser turns these instructions into the processor's, and not always one into one. That is what makes some
of them expensive.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs)
on x64 Windows and Linux: the table has a line for every instruction of the list, and the clock measures
itself as one cycle. The build is checked too. The generator has to run once for the four platforms, not
at all when nothing changed, again after a new line, and it has to name the place of a wrong one.

The table in this page is filled in a browser without a window, with a line for each instruction of its list. There
too, the clock has to measure itself as one cycle ([`ExampleGalleryTests.Pages`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Pages.cs)).
