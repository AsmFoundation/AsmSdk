# Flame: see what a web request does

A profiler, written in assembly. It sits inside .NET and writes down every method that is called and
every one that returns. Then it draws one request of a web application: what ran, in which order, and
for how long. Point at a call to read it. Click it to look closer, and click again to go back.

<figure class="ex-shot">
<iframe src="media/flame.html" title="A flame chart of one web request. Time runs to the right, and every call sits under the one that made it" height="440" loading="lazy"></iframe>
<figcaption>One request to a small shop, recorded on a PC. This is the page that the program writes, <code>flame.html</code>.</figcaption>
</figure>

For a chart of your own, in the repository's `samples` folder ([how to get it](index.md#running-them)):

```sh
cd Flame
dotnet run flame.cs
```

The command builds the shop next to it, an ordinary ASP.NET Core application. It asks the shop for one
page 5,000 times, and draws the last request.

Look at the five green slices inside the JSON. The shop works out its prices there, while the answer is
being written, because LINQ waits until somebody reads the list. No line of the code says so.

## The very first request

`dotnet run flame.cs -- --first` draws the first request instead of the last:

<figure class="ex-shot">
<img src="media/flame.png" width="1120" height="630" alt="A flame chart of several hundred thousand calls. Most of it belongs to ASP.NET Core, the JSON serializer and the rest of .NET, and very little to the shop's own code">
<figcaption>359,468 calls in 269 milliseconds, nearly all of them .NET getting ready. The last request, further up, made 327 in 0.02 milliseconds.</figcaption>
</figure>

## Your own program

Name the program and a method:

```sh
dotnet run flame.cs -- path/to/MyApp OrderService.Submit
```

`path/to/MyApp` is a project's folder, or a program that is built already. It starts as usual. Use it
until the method has run, and end it with Ctrl+C. The picture shows the last time that this method ran,
with everything around it. For a web application, a page's address as a third word asks for that page,
as in `dotnet run flame.cs -- Shop Prices.For search/tea`.

Nothing in the program changes. .NET loads a profiler when three environment variables name one, and
`flame.cs` sets them:

```text
CORECLR_ENABLE_PROFILING=1
CORECLR_PROFILER={F1A3E000-0000-4000-8000-000000000001}
CORECLR_PROFILER_PATH=<folder>/Profiler.dll
```

## Between any two instructions

.NET calls the library before and after every C# method, and saves no registers for it. So these two
functions have to leave every register as it was. Microsoft's C++ compiler cannot write such a function
for x64. In assembly it begins with four pushes and ends with four pops:

```nasm
%macro HOOK 3                           ; its name, the register that holds the method, the mark
%1:
    push    rax
    push    rdx
    push    r8
    push    r9
```

Between them is one note of 16 bytes: the time, the method and the thread. Any number of threads may
write one at the same moment, and `lock xadd` gives each a place of its own.

The notes go to a file that is mapped into memory. The system writes it to the disk by itself, so it is
complete even when the program is killed. That is how `flame.cs` ends the shop.

[`flame.asm`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Flame/Profiler/flame.asm) has all
of it, in 310 lines without the comments.

## What it costs

- **32 ns for each call,** which would take less than 1 ns otherwise. The time is in the picture too, so
  many small calls look longer than they are.
- **A slower start.** While .NET is watched, it leaves its precompiled code aside and compiles everything
  anew. The shop's first answer comes after 1.3 seconds instead of 0.6.
- **150 MB on the disk** while the program runs. `flame.cs` deletes the file when it has read it.

On an Intel Core i9-13900K. Small methods that the compiler has put into their callers do not appear: for
.NET they are no calls any more.

The profiler watches x64 programs on .NET 10 and 11, on Windows and Linux.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Flame.cs)
on x64 Windows and Linux, with .NET 10:

- **A program whose calls are known.** `Fib(20)` calls itself 21,891 times, and so many calls have to be in
  the notes. At one moment .NET's own `StackTrace` lists the open calls, and the notes must have the same.
  After an exception that ends four calls at once, the next call has to sit at the right depth again.
- **The shop.** In its first request the five prices must be there, each inside the JSON serializer.

.NET 11 was checked by hand, with the same program.
