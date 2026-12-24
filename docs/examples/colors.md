# Colors: add a function to SQLite

SQLite cannot tell how close two colors are. A small library in assembly teaches it: it adds one
SQL function, `vec_distance`, and any table can then be searched for the nearest color. The same
function finds the nearest song, picture or piece of text, because programs compare all of those
as lists of numbers.

In the repository's `samples` folder ([how to get it](index.md#running-them)):

```sh
dotnet run --project Colors/App
```

<figure class="ex-shot">
<img src="media/colors.png" width="1200" height="805" alt="Eight colors in a terminal. Each has the name nearest to it, such as cocoa or mustard yellow, and the next three names with their own colors">
<figcaption>Eight colors, the name nearest to each, and the next three.</figcaption>
</figure>

The names are 916 rows of an ordinary table. They come from the survey in which
[readers of XKCD named colors](https://xkcd.com/color/rgb/). The search is ordinary SQL:

```sql
SELECT name, hex FROM colors ORDER BY vec_distance(lab, $wanted) LIMIT 4
```

Ask for a color of your own with `dotnet run --project Colors/App -- "#ff8800"`.

## Assembly inside a program you did not write

A plugin has to be exactly what its host expects. SQLite decides on the library's name, its one
export, the calling convention, and a table of SQLite's own functions that it hands over.
[`Colors/Vec`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Colors/Vec) gives it all
of that on eight platforms, from two sources: `vec.asm` for x64 and `vec.s` for ARM64.

```xml
<Project Sdk="AsmFoundation.Sdk">
  <PropertyGroup>
    <RuntimeIdentifiers>win-x64;win-arm64;linux-x64;linux-arm64;linux-musl-x64;linux-musl-arm64;osx-x64;osx-arm64</RuntimeIdentifiers>
    <AssemblyName>vec</AssemblyName>
  </PropertyGroup>
</Project>
```

`dotnet build` makes `vec.dll`, `libvec.so` and `libvec.dylib`. Each is 2 to 5 KB, or 17.5 KB for
Apple silicon, whose file format pads more. None needs another library: every call into SQLite goes
through the table.

That table has some 270 entries, and this extension uses six. One `STRUCT` line names the six and
leaves room for the rest. The SDK works out where each one is, for both sources:

```nasm
STRUCT sqlite3_api, uint8_t _0[360], void* create_function, uint8_t _46[264], void* result_double, void* result_error, uint8_t _81[24], void* result_null, uint8_t _85[136], void* value_blob, void* value_bytes
```

From there, a call into SQLite reads like what it does:

```nasm
    mov     ARG1, [rbx]                     ; the blob first, its length after: the order SQLite asks
    call    [r15 + sqlite3_api.value_blob]  ; for, since either call may convert the value
    mov     r12, rax
```

`ARG1` is `rcx` on Windows and `rdi` on Linux and macOS, so one source serves all three.

## The arithmetic

When SQLite loads the library, the library asks the processor what it can do. With AVX and FMA it
compares 32 numbers a step, otherwise 4. The ARM64 source compares 16.

```nasm
%rep 4
    vmovups ymm4, [r12 + rax + i * 32]
    vsubps  ymm4, ymm4, [r13 + rax + i * 32]
    vfmadd231ps ymm %+ i, ymm4, ymm4
%assign i i + 1
%endrep
```

`dotnet run -c Release --project Colors/App -- --speed` searches 100,000 vectors of 384 numbers,
the size of a small text embedding. That takes 30 ms on one core of an Intel Core i9-13900K.

## In other programs

The same file works wherever SQLite does. In Python:

```python
import sqlite3

db = sqlite3.connect("colors.db")
db.enable_load_extension(True)
db.load_extension("./vec")          # "./libvec" on Linux and macOS
```

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs),
on five build machines, x64 and ARM64, each with its own build of the library:

- **In SQLite:** the names found for known colors, and the exit status for something that is no
  color.
- **On its own:** every length from 1 to 300 numbers against the same sum in 64-bit C#. Each
  vector ends right before a page that nobody may read, so one byte read too many ends the test.
- **At the edges:** `NULL` gives `NULL`, and two vectors of different lengths give an SQL error.
