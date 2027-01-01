# Electric sheep

![A flame like a burning fleece, orange to violet, blown around a black disc with a thin bright rim](sheep-61.jpg)

A program that draws [fractal flames](https://en.wikipedia.org/wiki/Fractal_flame), the pictures that Scott
Draves's screen saver [Electric Sheep](https://en.wikipedia.org/wiki/Electric_Sheep) dreams of.

Nobody designs a flame. C# invents a few crooked mirrors at random, and throws most of its ideas away. Assembly
throws eight points from mirror to mirror and leaves a grain of light wherever one lands, two billion times for
the picture above.

## Running it

It needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) and an x64 processor with AVX2, which
nearly every PC of the last ten years has. The assembler comes from nuget.org with the first build.

```sh
git clone --depth 1 https://github.com/AsmFoundation/AsmSdk
cd AsmSdk/samples/ElectricSheep/Dream
dotnet run -c Release
```

| Command | What it makes |
|---|---|
| `dotnet run -c Release` | a flock: 35 dreams on one sheet, `flock.bmp`, and their numbers |
| `dotnet run -c Release -- 61` | dream number 61, large: `sheep-61.bmp`, and its film before it is developed, `film-61.bmp` |
| `dotnet run -c Release -- 61 slowly` | the same dream after a thousand jumps, after ten thousand, and so on: `slowly-61.bmp` |
| `dotnet run -c Release -- 61 45` | two sheep and the six lambs between them: `lambs-61-45.bmp` |
| `dotnet run -c Release -- check` | compares the assembly with two versions in C#, cell for cell |
| `dotnet run -c Release -- race 61 4` | times the three versions, here on dream 61 and four cores |

The same number is always the same dream. These are the first 35 that are worth drawing:

```text
     2     5     6     7     9    10    13
    17    21    31    34    40    45    50
    51    56    57    61    70    71    77
    82    85    86    88    89    92    95
   103   107   108   111   112   115   122
```

## What is where

- [`Sheep/flame.asm`](Sheep/flame.asm): the jumps, eight points at a time. The library is this one file.
- [`Dream/Dreamer.cs`](Dream/Dreamer.cs): invents a dream from its number, points the camera at it, and decides whether
  it is kept.
- [`Dream/Darkroom.cs`](Dream/Darkroom.cs): turns visits into light, and light into a picture.
- [`Dream/Rivals.cs`](Dream/Rivals.cs): the same jumps twice in C#, as a plain loop and with .NET's SIMD types. All
  three leave exactly the same film.
- [`Dream/Program.cs`](Dream/Program.cs): the commands above.

The recipe is from Scott Draves and Erik Reckase, [The Fractal Flame Algorithm](https://flam3.com/flame_draves.pdf).
