# Seven versions of one function, measured

The numbers on [Sprint's page](https://asmfoundation.github.io/AsmSdk/examples/sprint.html), and how to get
your own:

```sh
bash measure.sh
```

It needs Linux on x64, or WSL, with the .NET 10 SDK, clang or gcc, curl, xz and Python 3. It downloads AWS's
emulator and Node.js, checks both by their SHA-256, builds the seven programs, and works in `/var/tmp/sprint`.
Nothing is sent to AWS.

## What one number means

For each cold start, [`cold.py`](cold.py) starts a new emulator and sends one request. The emulator starts the
function's program, waits until the program asks for its first event, hands the event over, and passes the
answer back. The seven take turns, and every round begins with another one.

- **Cold start:** from sending the request to having the whole answer. The emulator's own work is in it,
  for all seven alike.
- **Ready:** from the program's start until it asks for its first event, by the emulator's own report.
- **First and later answers:** the time from the event to the answer, for the first one and for the thirty that
  follow.
- **Processor time and memory:** what the program has used after its first answer. Memory is the
  proportional set size, in which a page shared with other programs counts for its share only.

## The result

2026-12-24: medians of 41 cold starts, in milliseconds. The PC was quiet.

| The same chart, made by | Source | Cold start | Middle half | Ready | First answer | Later answers | Processor time | Memory, KB | Size, bytes |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Assembly | `Bars` | 1.38 | 1.14 to 1.77 | 0.44 | 0.22 | 0.28 | 0.19 | 20 | 3,736 |
| C# and the assembly loop, Native AOT | `Function` | 3.21 | 2.89 to 3.79 | 1.55 | 0.72 | 0.32 | 1.79 | 2,810 | 2,217,392 |
| C# with the same loop in C#, Native AOT | `measured/OwnLoop` | 3.36 | 2.93 to 3.59 | 1.67 | 0.67 | 0.31 | 2.00 | 3,314 | 2,720,848 |
| C# on AWS's package, Native AOT | `measured/Amazon` | 6.29 | 6.03 to 6.68 | 3.78 | 1.23 | 0.50 | 5.45 | 8,443 | 8,026,848 |
| Node.js 24 | `measured/node` | 24.73 | 23.94 to 27.27 | 19.39 | 2.65 | 0.74 | 24.87 | 48,568 | 2,163 |
| Python 3.12 | `measured/python` | 28.72 | 27.21 to 30.74 | 25.11 | 0.72 | 0.51 | 27.40 | 11,227 | 1,742 |
| C# on AWS's package, .NET runtime | `measured/Amazon` | 153.64 | 141.13 to 167.62 | 118.35 | 19.87 | 0.62 | 95.35 | 31,009 | 899,672 |

Every single number is in [`2026-12-24-cold.json`](2026-12-24-cold.json).

The versions: AWS's emulator 1.38, .NET 10.0.405, Node.js 24.24.0, Python 3.12.3, Ubuntu 24.04 in WSL 2 on an
Intel Core i9-13900K.

## All seven say the same

[`same.py`](same.py) sends 3,000 random links to five of them (AWS's package only wraps the same C# code) and
compares the answers. Every picture was the same, byte for byte.

## What it does not say

- **How long it takes in the cloud.** There, AWS first starts a small machine for the function, and that comes
  on top. It is the same for all seven.
- **How fast AWS's own runtimes for Node.js and Python are.** Here both languages run in a
  [custom runtime](https://docs.aws.amazon.com/lambda/latest/dg/runtimes-custom.html) of a few lines, as the
  assembly does.
