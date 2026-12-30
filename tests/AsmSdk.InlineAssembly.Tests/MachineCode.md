# Machine code around a text

What .NET writes for the C# around a text, and what the package makes of it before anybody runs it (`generated/AsmInside.cs`). Each case has three listings: the text's own
machine code, the method as the JIT has written it, and the method afterwards. The bytes are what counts; the words behind them are for the reader. An ARM64 instruction is written as
one number, as ARM's manual and .NET's own listings do.

`text windows 8` says for which system the text is, and in which register the key arrives, by the CPU's number (rdx is 2, r8 is 8). `called` behind that is for a text that cannot stand
inside, and `stays` for one that could, but keeps its call because of what stands around it.

The listings are from .NET 10 (`DOTNET_JitDisasm`), and those with counters were made of a library that Microsoft's tool for test coverage has gone over.

## x64: optimized code

```text windows 8
03CA                  add     ecx, edx
488BC1                mov     rax, rcx
```

```before
4863C9                movsxd  rcx, ecx
4863D2                movsxd  rdx, edx
49B863A24CAF0968E21A  mov     r8, 0x1AE26809AF4CA263
FF1515D92000          call    [C0]
488BD8                mov     rbx, rax
0FAEF8                sfence
0FAEF8                sfence
833D1D6FED5F00        cmp     dword ptr [stop], 0
```

```after
4863C9                movsxd  rcx, ecx
4863D2                movsxd  rdx, edx
660F1F840000000000    nop
0F1F8000000000        nop
03CA                  add     ecx, edx
488BC1                mov     rax, rcx
488BD8                mov     rbx, rax
90                    nop
833D1D6FED5F00        cmp     dword ptr [stop], 0
```

## x64: a direct call on Linux

```text linux 2
8D0437                lea     eax, [rdi+rsi]
```

```before
4863F6                movsxd  rsi, esi
48BA63A24CAF0968E21A  mov     rdx, 0x1AE26809AF4CA263
E811223344            call    C0
0FAEF8                sfence
C3                    ret
```

```after
4863F6                movsxd  rsi, esi
660F1F840000000000    nop
660F1F440000          nop
8D0437                lea     eax, [rdi+rsi]
C3                    ret
```

## x64: optimized code with counters

The counter behind the call and the one behind the first instruction that makes room come behind the text, in their order. The last one stands behind the room and stays where it is.

```text windows 8
03CA                  add     ecx, edx
488BC1                mov     rax, rcx
```

```before
49B862D4890F9A010000  mov     r8, 0x19A0F89D462
41C60001              mov     byte ptr [r8], 1
4863C9                movsxd  rcx, ecx
4863D2                movsxd  rdx, edx
49B863A24CAF0968E21A  mov     r8, 0x1AE26809AF4CA263
FF15AB2A2100          call    [C0]
488BD8                mov     rbx, rax
48B863D4890F9A010000  mov     rax, 0x19A0F89D463
C60001                mov     byte ptr [rax], 1
0FAEF8                sfence
48B864D4890F9A010000  mov     rax, 0x19A0F89D464
C60001                mov     byte ptr [rax], 1
0FAEF8                sfence
48B865D4890F9A010000  mov     rax, 0x19A0F89D465
C60001                mov     byte ptr [rax], 1
```

```after
49B862D4890F9A010000  mov     r8, 0x19A0F89D462
41C60001              mov     byte ptr [r8], 1
4863C9                movsxd  rcx, ecx
4863D2                movsxd  rdx, edx
660F1F840000000000    nop
0F1F8000000000        nop
03CA                  add     ecx, edx
488BC1                mov     rax, rcx
488BD8                mov     rbx, rax
48B863D4890F9A010000  mov     rax, 0x19A0F89D463
C60001                mov     byte ptr [rax], 1
48B864D4890F9A010000  mov     rax, 0x19A0F89D464
C60001                mov     byte ptr [rax], 1
90                    nop
48B865D4890F9A010000  mov     rax, 0x19A0F89D465
C60001                mov     byte ptr [rax], 1
```

## x64: a debug build with counters

Here the address of the counters is loaded from a place that is named by its distance. The instruction moves and the place does not, so the distance gets shorter by as much: by 5 bytes for
the first one, and by 2 for the second.

```text windows 8
03CA                  add     ecx, edx
488BC1                mov     rax, rcx
```

```before
8B4510                mov     eax, dword ptr [rbp+0x10]
4863C8                movsxd  rcx, eax
49B863A24CAF0968E21A  mov     r8, 0x1AE26809AF4CA263
FF1505E12000          call    [C0]
488945A8              mov     qword ptr [rbp-0x58], rax
488B05A2C4EBFF        mov     rax, qword ptr [counters]
B903000000            mov     ecx, 3
4863C9                movsxd  rcx, ecx
C6040801              mov     byte ptr [rax+rcx], 1
488B45A8              mov     rax, qword ptr [rbp-0x58]
488945F0              mov     qword ptr [rbp-0x10], rax
0FAEF8                sfence
488B0584C4EBFF        mov     rax, qword ptr [counters]
B904000000            mov     ecx, 4
4863C9                movsxd  rcx, ecx
C6040801              mov     byte ptr [rax+rcx], 1
90                    nop
0FAEF8                sfence
488B056DC4EBFF        mov     rax, qword ptr [counters]
EB6B                  jmp     further
```

```after
8B4510                mov     eax, dword ptr [rbp+0x10]
4863C8                movsxd  rcx, eax
660F1F840000000000    nop
0F1F8000000000        nop
03CA                  add     ecx, edx
488BC1                mov     rax, rcx
488945A8              mov     qword ptr [rbp-0x58], rax
488B059DC4EBFF        mov     rax, qword ptr [counters]
B903000000            mov     ecx, 3
4863C9                movsxd  rcx, ecx
C6040801              mov     byte ptr [rax+rcx], 1
488B45A8              mov     rax, qword ptr [rbp-0x58]
488945F0              mov     qword ptr [rbp-0x10], rax
488B0582C4EBFF        mov     rax, qword ptr [counters]
B904000000            mov     ecx, 4
4863C9                movsxd  rcx, ecx
C6040801              mov     byte ptr [rax+rcx], 1
6690                  nop
488B056DC4EBFF        mov     rax, qword ptr [counters]
EB6B                  jmp     further
```

## x64: the counters' address comes from the frame

```text windows 8
03CA                  add     ecx, edx
488BC1                mov     rax, rcx
```

```before
49B863A24CAF0968E21A  mov     r8, 0x1AE26809AF4CA263
FF15AB2A2100          call    [C0]
488B4DE8              mov     rcx, qword ptr [rbp-0x18]
C6410301              mov     byte ptr [rcx+0x03], 1
0FAEF8                sfence
C6410401              mov     byte ptr [rcx+0x04], 1
0FAEF8                sfence
C3                    ret
```

```after
660F1F840000000000    nop
0F1F8000000000        nop
03CA                  add     ecx, edx
488BC1                mov     rax, rcx
488B4DE8              mov     rcx, qword ptr [rbp-0x18]
C6410301              mov     byte ptr [rcx+0x03], 1
C6410401              mov     byte ptr [rcx+0x04], 1
90                    nop
C3                    ret
```

## x64: 64 bits that nobody can explain

They could be a reference, and a garbage collection in the middle of the text would take what is in rcx for one. So the text is called, and only the room goes.

```text windows 8 stays
03CA                  add     ecx, edx
488BC1                mov     rax, rcx
```

```before
49B863A24CAF0968E21A  mov     r8, 0x1AE26809AF4CA263
FF15AB2A2100          call    [C0]
488B4DE8              mov     rcx, qword ptr [rbp-0x18]
48894108              mov     qword ptr [rcx+0x08], rax
0FAEF8                sfence
0FAEF8                sfence
C3                    ret
```

```after
49B863A24CAF0968E21A  mov     r8, 0x1AE26809AF4CA263
FF15AB2A2100          call    [C0]
488B4DE8              mov     rcx, qword ptr [rbp-0x18]
48894108              mov     qword ptr [rcx+0x08], rax
660F1F440000          nop
C3                    ret
```

## x64: a text that can only be called, with counters

```text windows 8 called
03CA                  add     ecx, edx
488BC1                mov     rax, rcx
```

```before
49B863A24CAF0968E21A  mov     r8, 0x1AE26809AF4CA263
FF15AB2A2100          call    [C0]
48B863D4890F9A010000  mov     rax, 0x19A0F89D463
C60001                mov     byte ptr [rax], 1
0FAEF8                sfence
48B864D4890F9A010000  mov     rax, 0x19A0F89D464
C60001                mov     byte ptr [rax], 1
0FAEF8                sfence
C3                    ret
```

```after
49B863A24CAF0968E21A  mov     r8, 0x1AE26809AF4CA263
FF15AB2A2100          call    [C0]
48B863D4890F9A010000  mov     rax, 0x19A0F89D463
C60001                mov     byte ptr [rax], 1
0F1F00                nop
48B864D4890F9A010000  mov     rax, 0x19A0F89D464
C60001                mov     byte ptr [rax], 1
0F1F00                nop
C3                    ret
```

## x64: something else behind the call

Nothing changes where the code is not what .NET is known to write.

```text windows 8 stays
03CA                  add     ecx, edx
488BC1                mov     rax, rcx
```

```before
49B863A24CAF0968E21A  mov     r8, 0x1AE26809AF4CA263
FF15AB2A2100          call    [C0]
4803C1                add     rax, rcx
0FAEF8                sfence
0FAEF8                sfence
C3                    ret
```

```after
49B863A24CAF0968E21A  mov     r8, 0x1AE26809AF4CA263
FF15AB2A2100          call    [C0]
4803C1                add     rax, rcx
0FAEF8                sfence
0FAEF8                sfence
C3                    ret
```

## ARM64: optimized code

```text arm64
0B010000              add     w0, w0, w1
93407C00              sxtw    x0, w0
```

```before
52944C63              mov     w3, #0xA263
489FFC43              stlrh   w3, [x2]
52828BE3              mov     w3, #0x145F
489FFC43              stlrh   w3, [x2]
93407C00              sxtw    x0, w0
93407C21              sxtw    x1, w1
D28F5902              movz    x2, #0x7AC8
F2A06062              movk    x2, #0x0303 LSL #16
F2C80002              movk    x2, #0x4000 LSL #32
F9400042              ldr     x2, [x2]
D63F0040              blr     x2
AA0003F4              mov     x20, x0
D503203F              yield
D503203F              yield
34000140              cbz     w0, further
```

```after
D503201F              nop
D503201F              nop
D503201F              nop
D503201F              nop
93407C00              sxtw    x0, w0
93407C21              sxtw    x1, w1
D503201F              nop
D503201F              nop
D503201F              nop
D503201F              nop
D503201F              nop
0B010000              add     w0, w0, w1
93407C00              sxtw    x0, w0
AA0003F4              mov     x20, x0
34000140              cbz     w0, further
```

## ARM64: optimized code with counters

```text arm64
0B010000              add     w0, w0, w1
93407C00              sxtw    x0, w0
```

```before
52944C63              mov     w3, #0xA263
489FFC43              stlrh   w3, [x2]
52828BE3              mov     w3, #0x145F
489FFC43              stlrh   w3, [x2]
93407C00              sxtw    x0, w0
93407C21              sxtw    x1, w1
D28F5902              movz    x2, #0x7AC8
F2A06062              movk    x2, #0x0303 LSL #16
F2C80002              movk    x2, #0x4000 LSL #32
F9400042              ldr     x2, [x2]
D63F0040              blr     x2
AA0003F4              mov     x20, x0
52800020              mov     w0, #1
39003A60              strb    w0, [x19, #0x0E]
D503203F              yield
39003E60              strb    w0, [x19, #0x0F]
D503203F              yield
39004260              strb    w0, [x19, #0x10]
```

```after
D503201F              nop
D503201F              nop
D503201F              nop
D503201F              nop
93407C00              sxtw    x0, w0
93407C21              sxtw    x1, w1
D503201F              nop
D503201F              nop
D503201F              nop
D503201F              nop
D503201F              nop
0B010000              add     w0, w0, w1
93407C00              sxtw    x0, w0
AA0003F4              mov     x20, x0
52800020              mov     w0, #1
39003A60              strb    w0, [x19, #0x0E]
39003E60              strb    w0, [x19, #0x0F]
39004260              strb    w0, [x19, #0x10]
```

## ARM64: the counters' address comes from the frame

```text arm64
0B010000              add     w0, w0, w1
```

```before
52944C62              mov     w2, #0xA263
489FFC22              stlrh   w2, [x1]
52828BE2              mov     w2, #0x145F
489FFC22              stlrh   w2, [x1]
AA1F03E1              mov     x1, xzr
F9400042              ldr     x2, [x2]
D63F0040              blr     x2
AA0003F3              mov     x19, x0
F9400FAC              ldr     x12, [fp, #0x18]
5280002F              mov     w15, #1
39003D8F              strb    w15, [x12, #0x0F]
D503203F              yield
F9400FAC              ldr     x12, [fp, #0x18]
3900418F              strb    w15, [x12, #0x10]
D503203F              yield
F9400FAC              ldr     x12, [fp, #0x18]
```

```after
D503201F              nop
D503201F              nop
D503201F              nop
D503201F              nop
AA1F03E1              mov     x1, xzr
D503201F              nop
D503201F              nop
0B010000              add     w0, w0, w1
AA0003F3              mov     x19, x0
F9400FAC              ldr     x12, [fp, #0x18]
5280002F              mov     w15, #1
39003D8F              strb    w15, [x12, #0x0F]
F9400FAC              ldr     x12, [fp, #0x18]
3900418F              strb    w15, [x12, #0x10]
D503201F              nop
F9400FAC              ldr     x12, [fp, #0x18]
```

## ARM64: a debug build with counters

```text arm64
0B010000              add     w0, w0, w1
93407C00              sxtw    x0, w0
```

```before
52944C60              mov     w0, #0xA263
489FFC20              stlrh   w0, [x1]
52828BE0              mov     w0, #0x145F
D2963001              movz    x1, #0xB180
F2A031C1              movk    x1, #0x018E LSL #16
F2C80001              movk    x1, #0x4000 LSL #32
489FFC20              stlrh   w0, [x1]
B9406FA0              ldr     w0, [fp, #0x6C]
93407C00              sxtw    x0, w0
D28DFA02              movz    x2, #0x6FD0
F9400042              ldr     x2, [x2]
D63F0040              blr     x2
F90013A0              str     x0, [fp, #0x20]
D2960B00              movz    x0, #0xB058
F2A031C0              movk    x0, #0x018E LSL #16
F2C80000              movk    x0, #0x4000 LSL #32
F9400000              ldr     x0, [x0]
528001C1              mov     w1, #14
52800022              mov     w2, #1
3821D802              strb    w2, [x0, w1, SXTW]
F94013A0              ldr     x0, [fp, #0x20]
F9001FA0              str     x0, [fp, #0x38]
D503203F              yield
F9400000              ldr     x0, [x0]
528001E1              mov     w1, #15
52800022              mov     w2, #1
3821D802              strb    w2, [x0, w1, SXTW]
D503201F              nop
D503203F              yield
D503201F              nop
```

```after
D503201F              nop
D503201F              nop
D503201F              nop
D2963001              movz    x1, #0xB180
F2A031C1              movk    x1, #0x018E LSL #16
F2C80001              movk    x1, #0x4000 LSL #32
D503201F              nop
B9406FA0              ldr     w0, [fp, #0x6C]
93407C00              sxtw    x0, w0
D503201F              nop
D503201F              nop
D503201F              nop
0B010000              add     w0, w0, w1
93407C00              sxtw    x0, w0
F90013A0              str     x0, [fp, #0x20]
D2960B00              movz    x0, #0xB058
F2A031C0              movk    x0, #0x018E LSL #16
F2C80000              movk    x0, #0x4000 LSL #32
F9400000              ldr     x0, [x0]
528001C1              mov     w1, #14
52800022              mov     w2, #1
3821D802              strb    w2, [x0, w1, SXTW]
F94013A0              ldr     x0, [fp, #0x20]
F9001FA0              str     x0, [fp, #0x38]
F9400000              ldr     x0, [x0]
528001E1              mov     w1, #15
52800022              mov     w2, #1
3821D802              strb    w2, [x0, w1, SXTW]
D503201F              nop
D503201F              nop
```

## ARM64: 64 bits that nobody can explain

The marks stay as well: without them nobody would find the place again.

```text arm64 stays
0B010000              add     w0, w0, w1
```

```before
52944C62              mov     w2, #0xA263
489FFC22              stlrh   w2, [x1]
52828BE2              mov     w2, #0x145F
489FFC22              stlrh   w2, [x1]
D63F0040              blr     x2
F9400FAC              ldr     x12, [fp, #0x18]
F9000180              str     x0, [x12]
D503203F              yield
D65F03C0              ret
```

```after
52944C62              mov     w2, #0xA263
489FFC22              stlrh   w2, [x1]
52828BE2              mov     w2, #0x145F
489FFC22              stlrh   w2, [x1]
D63F0040              blr     x2
F9400FAC              ldr     x12, [fp, #0x18]
F9000180              str     x0, [x12]
D503203F              yield
D65F03C0              ret
```

## ARM64: a text that can only be called, with counters

```text arm64 called
0B010000              add     w0, w0, w1
```

```before
52944C62              mov     w2, #0xA263
489FFC22              stlrh   w2, [x1]
52828BE2              mov     w2, #0x145F
489FFC22              stlrh   w2, [x1]
D63F0040              blr     x2
39003A60              strb    w0, [x19, #0x0E]
D503203F              yield
39003E60              strb    w0, [x19, #0x0F]
D503203F              yield
D65F03C0              ret
```

```after
D503201F              nop
D503201F              nop
D503201F              nop
D503201F              nop
D63F0040              blr     x2
39003A60              strb    w0, [x19, #0x0E]
D503201F              nop
39003E60              strb    w0, [x19, #0x0F]
D503201F              nop
D65F03C0              ret
```
