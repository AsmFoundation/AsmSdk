# Sprint: a cloud function that is ready at once

AWS Lambda starts a function's program when somebody calls it, and the caller waits until it is ready.
This one is ready in 0.4 milliseconds. It turns a link into a bar chart, for a README or an email.
Type something into the link: here the function runs in your browser, and starts again for every letter.

<figure class="ex-shot ex-live ex-sprint">
<div class="ex-stage">
<img src="media/sprint/chart.svg" width="720" height="146" alt="A bar chart with four bars: Tea 12, Coffee 30.5, Cocoa 21 and Water 44">
<div class="ex-cloud" hidden>
<label class="ex-link"><span>https://…/?</span><input type="text" value="Tea=12&amp;Coffee=30.5&amp;Cocoa=21&amp;Water=44" spellcheck="false" autocapitalize="off" autocomplete="off" aria-label="The link's part after the question mark"></label>
<div class="ex-chart"></div>
</div>
</div>
<div class="wasm-demo-bar" hidden>
<span class="wasm-demo-numbers ex-numbers"></span>
<span class="wasm-demo-controls"><span>Each part is a name, <code>=</code> and a number.</span></span>
</div>
<figcaption>The function itself in WebAssembly, 2.3 KB. What it answers is the picture, as SVG.</figcaption>
</figure>
<script type="module" src="media/sprint/sprint.js"></script>

For AWS it is a program for Linux. In the repository's `samples` folder
([how to get it](index.md#running-them)):

```sh
dotnet publish Sprint/Bars
```

That makes `Sprint/Bars/function.zip`, the file that AWS wants. It has 2,453 bytes, and one program in it.
Upload it as a function with the runtime `provided.al2023` for x86_64.

<figure class="ex-shot">
<video src="media/sprint.mp4" poster="media/sprint.png" width="1120" height="630" autoplay muted loop playsinline controls aria-label="Seven bars grow at the same time. Assembly is done after 1.4 milliseconds, C# with assembly after 3.2, C# alone after 3.4, C# with the AWS package after 6.3, Node.js after 24.7, Python after 28.7 and C# on the .NET runtime after 153.6"></video>
<figcaption>From the call to the answer when nothing is running yet, in milliseconds, played 20 times slower. Measured in the emulator that AWS publishes.</figcaption>
</figure>

It has not run in the cloud yet. There, AWS first starts a small machine for the function, and that time
comes on top of all seven.

## Try it without AWS

On Linux, or in WSL, AWS's emulator calls the function as Lambda would:

```sh
curl -Lo rie https://github.com/aws/aws-lambda-runtime-interface-emulator/releases/latest/download/aws-lambda-rie
chmod +x rie
./rie Sprint/Bars/bin/Release/freestanding/linux-x64/publish/bootstrap bars &
curl -d '{"rawQueryString":"Tea=12&Coffee=30.5"}' http://localhost:8080/2015-03-31/functions/function/invocations
```

The answer is JSON with a picture in it, as SVG. A web browser would get the picture itself, through the
function's own address: `https://.../?Tea=12&Coffee=30.5`.

## In this page

[`bars.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Sprint/Page/bars.wasm.s) is the function without the part that talks to Lambda. It takes
the same event and gives the same answer. For each letter that you type, the page compiles the module, starts it in
an empty memory, asks it once and throws it away.

## Assembly and C# in one file

The part that talks to AWS is a library of its own. It asks for the next event, hands it to a function, sends
the answer back, and asks again. One line declares it:

```nasm
PROTO int32_t lambda_run(const char* api, int32_t (*answer)(const uint8_t* event, int32_t size, uint8_t* reply, int32_t room))
```

The assembly function links this library, and so does the one in C#:

```xml
<PublishAot>true</PublishAot>
...
<ProjectReference Include="../Lambda/Lambda.asmproj" />
```

```csharp
return Lambda.Runtime.LambdaRun(api, &Answer);

[UnmanagedCallersOnly]
static int Answer(byte* request, int length, byte* reply, int room)
{
```

`dotnet publish Sprint/Function` compiles the C# to machine code and puts both into one executable. It
needs Linux, because .NET compiles machine code only for the system it runs on. Lambda's own Linux has an
older C library than most, so for the real cloud, build it on
[Amazon Linux 2023](https://docs.aws.amazon.com/lambda/latest/dg/dotnet-native-aot.html).

## Seven versions of one function

| The same chart, made by | Cold start | Ready after | Processor time | Memory | Size |
|---|---:|---:|---:|---:|---:|
| Assembly | 1.4 ms | 0.4 ms | 0.2 ms | 20 KB | 3.8 KB |
| C# and the assembly loop, Native AOT | 3.2 ms | 1.6 ms | 1.8 ms | 3 MB | 2.2 MB |
| C# with the same loop in C#, Native AOT | 3.4 ms | 1.7 ms | 2.0 ms | 3 MB | 2.7 MB |
| C# on AWS's package, Native AOT | 6.3 ms | 3.8 ms | 5.5 ms | 8 MB | 8.0 MB |
| Node.js 24 | 24.7 ms | 19.4 ms | 24.9 ms | 47 MB | 2.2 KB and Node.js |
| Python 3.12 | 28.7 ms | 25.1 ms | 27.4 ms | 11 MB | 1.7 KB and Python |
| C# on AWS's package, .NET runtime | 153.6 ms | 118.4 ms | 95.4 ms | 30 MB | 0.9 MB and .NET |

Medians of 41 cold starts, taken in turns, in WSL 2 on an Intel Core i9-13900K.
[`Sprint/measured`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Sprint/measured) has all seven
sources and the script that repeats this.

**Look at the second and third line.** The same loop written in C# is as fast. There the assembly saves half a
megabyte, and no time. The step that counts is the one away from the general package, which also does
more: logging, for example. The runtimes that AWS itself provides for Node.js and Python were not measured.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Sprint.cs):

- **The zip,** on all five build machines: one program, called `bootstrap`, marked as one that may run.
- **The pictures,** on Linux x64: 400 random links, in one piece and in chunks. The assembly function has to draw
  exactly what the C# code draws.
- **The C# function,** compiled there too. It gets an event of 5.9 MB, and an exception in it has to reach
  Lambda as an error. The assembly function takes events up to 64 KB, and answers a longer one with an error.
- **In this page:** 2,000 more random links, whose pictures have to be the C# ones too
  ([`ExampleGalleryTests.Pages`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Pages.cs)).
