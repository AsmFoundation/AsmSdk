# Colors: add a function to SQLite

SQLite cannot tell how close two colors are. A small library in assembly teaches it: it adds one SQL
function, `vec_distance`, and any table can then be searched for the nearest color. Here SQLite runs in
this page, with that function in it. Move across the colors, and it finds their names.

<figure class="ex-shot ex-live ex-colors">
<div class="ex-stage">
<img src="media/colors.png" width="1200" height="805" alt="Eight colors in a terminal. Each has the name nearest to it, such as cocoa or mustard yellow, and the next three names with their own colors">
<div class="ex-paint" hidden>
<p class="ex-name"><code>#8c5a3c</code><strong>cocoa</strong></p>
<ol><li></li><li></li><li></li></ol>
<div class="ex-field"><canvas width="720" height="150" role="img" aria-label="A field with every hue from left to right, light at the top and dark at the bottom"></canvas><span class="ex-ring"></span></div>
</div>
</div>
<div class="wasm-demo-bar" hidden>
<span class="wasm-demo-numbers ex-numbers"></span>
<span class="wasm-demo-controls"><label class="wasm-demo-choice">A color of your own <input type="color" value="#8c5a3c"></label></span>
</div>
<figcaption>SQLite's own WebAssembly build, and one function of 1.3 KB that it did not have.</figcaption>
</figure>
<script type="module" src="media/colors/colors.js"></script>

The same function finds the nearest song, picture or piece of text, because programs compare all of
those as lists of numbers. On your computer it is a library that any SQLite can load. In the repository's
`samples` folder ([how to get it](index.md#running-them)):

```sh
dotnet run --project Colors/App
```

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

## SQLite in this page

A web page cannot load a library. Here it does not have to.
[SQLite's own WebAssembly build](https://www.npmjs.com/package/@sqlite.org/sqlite-wasm) takes its memory from
the page and shows its table of functions, and that is all a guest needs.
[`vec.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Colors/Page/vec.wasm.s) works in SQLite's memory, calls SQLite's functions by name, and
the page puts it into the table:

```js
  const table = sqlite.__indirect_function_table, number = table.grow(1);
  table.set(number, exports.distance);
  database.check(exports.sqlite3_vec_init(database.address, number));
```

From then on SQLite calls it for each row, like a function of its own. [Turbo](turbo.md) enters FFmpeg the same
way.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs),
on five build machines, x64 and ARM64, each with its own build of the library:

- **In SQLite:** the names found for known colors, and the exit status for something that is no
  color.
- **On its own:** every length from 1 to 300 numbers against the same sum in 64-bit C#. Each
  vector ends right before a page that nobody may read, so one byte read too many ends the test.
- **At the edges:** `NULL` gives `NULL`, and two vectors of different lengths give an SQL error.

The version in this page gets vectors of up to 400 floats. In a browser, SQLite has to find the same names with it
as the C# program finds with the library ([`ExampleGalleryTests.Pages`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Pages.cs)).
