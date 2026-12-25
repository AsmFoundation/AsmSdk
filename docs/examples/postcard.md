# Postcard: ship a website as one file

The program is 5 KB, and it is the whole website: a web server with its pages inside. A container
needs nothing else around it. There is no Linux distribution in there, no shell and no other file.

In the repository's `samples` folder ([how to get it](index.md#running-them)):

```sh
dotnet run --project Postcard
```

<figure class="ex-shot">
<img src="media/postcard.png" width="1200" height="675" alt="A web page that looks like a postcard: mountains at dusk on the left, a short letter and a stamp on the right">
<figcaption>What it serves at <code>http://localhost:8080</code>.</figcaption>
</figure>

The program runs on Linux x64. On Windows, `dotnet run` starts it in WSL. With Docker, it also runs as
a container:

```sh
cd Postcard
dotnet publish -r linux-x64 -o out
docker build -t postcard .
docker run --rm -p 8080:8080 postcard
```

The [Dockerfile](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Postcard/Dockerfile)
starts from `scratch`, an empty file system, and copies one file into it:

```dockerfile
FROM scratch
COPY out/postcard /postcard
USER 65534:65534
EXPOSE 8080
ENTRYPOINT ["/postcard"]
```

## The pages go in during the build

The pages are ordinary files in `www/`. Before the assembler runs, a target of the project runs
`pack.cs`, a single C# file. It compresses each page and puts the finished HTTP answer in front:

```xml
<Target Name="PackPages" BeforeTargets="AsmPrepare" Inputs="@(Page);pack.cs" Outputs="$(IntermediateOutputPath)gen/site.inc">
  <Exec Command="dotnet run --file pack.cs -- www &quot;$(IntermediateOutputPath)gen&quot;" />
  <ItemGroup>
    <AsmIncludeDirectory Include="$(IntermediateOutputPath)gen/" />
    <None Include="$(IntermediateOutputPath)gen/site.inc" />
    <FileWrites Include="$(IntermediateOutputPath)gen/*" />
  </ItemGroup>
</Target>
```

The source takes the answers in with `%include "site.inc"`, where NASM's `incbin` places each file.
At run time the program opens nothing. It finds the path in a table, and the answer is ready:

```nasm
.found:
    mov     esi, [r9 + ROUTE.answer]
    add     rsi, r8
    mov     edx, [r9 + ROUTE.answer_length]
    test    r10d, r10d
    cmovnz  edx, [r9 + ROUTE.head_length]
    ret
```

Change a file in `www/`, and the next build makes a new program. Change nothing, and the generator
does not even start. [Cycles](cycles.md) shows what a generator needs when a project builds for
several platforms.

## What it answers

- `GET` and `HEAD`, in HTTP/1.1 and 1.0, on connections that stay open.
- Several requests in one packet, and requests that arrive in pieces.
- `404` with a page of its own, and `405` for anything that wants to write.
- About a thousand connections at once, on one thread. A visitor who reads slowly holds up nobody.

It leaves three things to a proxy in front of it, which a public site has anyway: TLS, HTTP/2, and
time limits for visitors who connect and then say nothing.

## Stopping at once

In a container the program is process number 1, and Linux drops a stop signal for that process
unless it asked for the signal. That is why some containers take ten seconds to stop: Docker waits,
then kills them. This program asks to receive the signal as something to read, like a request, and
ends within about a millisecond.

## Measured

- **5,488 bytes** for the program, with five pages and pictures in it.
- **0.3 ms** from its start to the first page.
- **36 KB** of memory while it serves a few visitors.

On an Intel Core i9-13900K, in WSL 2.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs)
on Linux x64:

- **The file:** static, no interpreter, no library, below 6 KB.
- **The answers:** each page equals its file in `www/`, byte for byte. Sixty requests in one packet
  come back in order, and so does one that arrives letter by letter.
- **The container:** made with the publish command and the Dockerfile above, it holds one file with
  something in it, serves the page, and stops without being killed.
