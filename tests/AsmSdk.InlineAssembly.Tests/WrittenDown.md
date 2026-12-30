# Translations written down

What the light bulb does to a file. Each case has a name, the offer that is taken with the version of C#, the members of a class with `$$` at
the caret, and the same members afterwards. `GivenATranslationToWriteDown` reads this file; every result has to be C# without a mark.

## a statement among others

asm.arm64, C# 14

```csharp
static int M(int a)
{
    asm = "add a, $$1";
    return a;
}
```

```csharp
static int M(int a)
{
    asm = "add a, 1";
    asm.arm64 = "add a, a, #1";
    return a;
}
```

## lines with labels, remarks and columns

asm.arm64, C# 14

```csharp
static int M(int* p, nint n)
{
    int sum = 0;
    $$asm = """
            ; from the end to the beginning

        .next:
            add     sum, [p + n*4 - 4]  ; one number
            dec     n
            jnz     .next               ; until none is left
        """;
    return sum;
}
```

```csharp
static int M(int* p, nint n)
{
    int sum = 0;
    asm = """
            ; from the end to the beginning

        .next:
            add     sum, [p + n*4 - 4]  ; one number
            dec     n
            jnz     .next               ; until none is left
        """;
    asm.arm64 = """
            // from the end to the beginning

        next:
            add     x16, p, n, lsl #2  // one number
            ldr     w17, [x16, #-4]
            add     sum, sum, w17
            sub     n, n, #1
            cbnz    n, next            // until none is left
        """;
    return sum;
}
```

## a text that takes room on the stack

asm.arm64, C# 14

```csharp
static long M(long a)
{
    asm = """
        ; keeps a copy
        push a          ; here
        add a, a
        add a, [rsp]$$
        pop rcx         ; and forgets it
        """;
    return a;
}
```

```csharp
static long M(long a)
{
    asm = """
        ; keeps a copy
        push a          ; here
        add a, a
        add a, [rsp]
        pop rcx         ; and forgets it
        """;
    asm.arm64 = """
        // keeps a copy
        sub sp, sp, #16
        str a, [sp, #8]   // here
        add a, a, a
        ldr x16, [sp, #8]
        add a, a, x16
        ldr x8, [sp, #8]  // and forgets it
        add sp, sp, #16
        """;
    return a;
}
```

## for Windows the lines stay as they are

asm.win_x64, C# 14

```csharp
static long M(long a)
{
    asm = """
            ; rdi belongs to C# there
            mov     rdi, a$$        ; a copy
        .again:
            shr     rdi, 1
            jnz     .again
            mov     a, rdi
        """;
    return a;
}
```

```csharp
static long M(long a)
{
    asm = """
            ; rdi belongs to C# there
            mov     rdi, a        ; a copy
        .again:
            shr     rdi, 1
            jnz     .again
            mov     a, rdi
        """;
    asm.win_x64 = """
            ; rdi belongs to C# there
            mov     r10, a        ; a copy
        .again:
            shr     r10, 1
            jnz     .again
            mov     a, r10
        """;
    return a;
}
```

## a remark behind the statement, and code behind it

asm.arm64, C# 14

```csharp
static int M(int a)
{
    asm = "add a, $$1"; // one more
    asm.x64 = "sub a, 1"; if (asm.skipped) a--;
    return a;
}
```

```csharp
static int M(int a)
{
    asm = "add a, 1"; // one more
    asm.arm64 = "add a, a, #1";
    asm.x64 = "sub a, 1"; if (asm.skipped) a--;
    return a;
}
```

## other code on the same line

asm.arm64, C# 14

```csharp
static int M(int a)
{
    asm = "add a, $$1"; return a;
}
```

```csharp
static int M(int a)
{
    asm = "add a, 1";
    asm.arm64 = "add a, a, #1";
    return a;
}
```

## behind an if without braces, which has an else

asm.arm64, C# 14

```csharp
static int M(int a, bool more)
{
    if (more) asm = "add a, $$1";
    else a--;
    return a;
}
```

```csharp
static int M(int a, bool more)
{
    if (more)
    {
        asm = "add a, 1";
        asm.arm64 = "add a, a, #1";
    }
    else a--;
    return a;
}
```

## behind the else

asm.arm64, C# 14

```csharp
static int M(int a, bool more)
{
    if (more) a--;
    else
        asm = "add a, $$1";
    return a;
}
```

```csharp
static int M(int a, bool more)
{
    if (more) a--;
    else
    {
        asm = "add a, 1";
        asm.arm64 = "add a, a, #1";
    }
    return a;
}
```

## behind a fixed, on lines of its own

asm.arm64, C# 14

```csharp
static int M(int[] data)
{
    int sum = 0;
    fixed (int* p = data)
        asm = """
            mov eax, [p]
            add eax, [p + 4]
            mov sum, eax$$
            """;
    return sum;
}
```

```csharp
static int M(int[] data)
{
    int sum = 0;
    fixed (int* p = data)
    {
        asm = """
            mov eax, [p]
            add eax, [p + 4]
            mov sum, eax
            """;
        asm.arm64 = """
            ldr w8, [p]
            ldr w16, [p, #4]
            add w8, w8, w16
            mov sum, w8
            """;
    }
    return sum;
}
```

## all of a method

asm.arm64, C# 14

```csharp
static void M() => asm = "$$pause";
```

```csharp
static void M()
{
    asm = "pause";
    asm.arm64 = "yield";
}
```

## a setter

asm.arm64, C# 14

```csharp
static int s_value;
static int Value { get => s_value; set => asm = $"mov dword [{&value}], $$1"; }
```

```csharp
static int s_value;
static int Value { get => s_value; set { asm = $"mov dword [{&value}], 1"; asm.arm64 = $"mov w16, #1; str w16, [{&value}]"; } }
```

## a lambda on one line, and one on several

asm.arm64, C# 14

```csharp
static void M()
{
    Action one = () => asm = "$$pause", two = null!;
}
```

```csharp
static void M()
{
    Action one = () => { asm = "pause"; asm.arm64 = "yield"; }, two = null!;
}
```

## a value with an answer in C# behind it

asm.arm64, C# 14

```csharp
static int M(int a, int b) => asm["lea $$eax, [a + b]"] ?? a + b;
```

```csharp
static int M(int a, int b) => asm.arm64["add w0, a, b"] ?? asm["lea eax, [a + b]"] ?? a + b;
```

## a value behind a cast

asm.arm64, C# 14

```csharp
static uint M(uint a) => (uint)asm["popcnt eax, $$a"]!;
```

```csharp
static uint M(uint a) => (uint)(asm.arm64["fmov s31, a; cnt v31.8b, v31.8b; addv b31, v31.8b; fmov w0, s31"] ?? asm["popcnt eax, a"])!;
```

## holes stay holes

asm.arm64, C# 14

```csharp
static int M(int a, int[] b)
{
    asm = $"add {a}, {$$b[0] + 1}";
    return a;
}
```

```csharp
static int M(int a, int[] b)
{
    asm = $"add {a}, {b[0] + 1}";
    asm.arm64 = $"add {a}, {a}, {b[0] + 1}";
    return a;
}
```

## names that are registers on the other CPU

asm.arm64, C# 14

```csharp
static int M(int x8, int w9)
{
    asm = "mov eax, w9; add x8, $$eax";
    return x8;
}
```

```csharp
static int M(int x8, int w9)
{
    asm = "mov eax, w9; add x8, eax";
    asm.arm64 = $"mov w8, {w9}; add {x8}, {x8}, w8";
    return x8;
}
```

## a register that is somebody's variable

asm.arm64, C# 14

```csharp
static int M(int a, int w8)
{
    asm = "mov eax, $$a; imul eax, eax, 1000; add a, eax";
    return a + w8;
}
```

```csharp
static int M(int a, int w8)
{
    asm = "mov eax, a; imul eax, eax, 1000; add a, eax";
    asm.arm64 = $"mov w8, {a}; mov w16, #1000; mul w8, w8, w16; add {a}, {a}, w8";
    return a + w8;
}
```

## braces of the assembler beside holes

asm.win_x64, C# 14

```csharp
static void M(float* x1)
{
    asm.x64 = $"mov rdi, {x1}; kxnorw k1, k1, k1; vmovups zmm0{{k1}}{{z}}, [rdi]; vmovups [rdi], $$zmm0";
    if (asm.skipped) x1[0] = 0;
}
```

```csharp
static void M(float* x1)
{
    asm.x64 = $"mov rdi, {x1}; kxnorw k1, k1, k1; vmovups zmm0{{k1}}{{z}}, [rdi]; vmovups [rdi], zmm0";
    asm.win_x64 = $"mov r10, {x1}; kxnorw k1, k1, k1; vmovups zmm0{{k1}}{{z}}, [r10]; vmovups [r10], zmm0";
    if (asm.skipped) x1[0] = 0;
}
```

## more than a line can hold

asm.arm64, C# 14

```csharp
static ulong M(ulong a)
{
    asm = "mov rax, a; shr rax, 1; mov rcx, 0x5555555555555555; and rax, rcx; sub a, rax; bswap a; ror $$a, 7";
    return a;
}
```

```csharp
static ulong M(ulong a)
{
    asm = "mov rax, a; shr rax, 1; mov rcx, 0x5555555555555555; and rax, rcx; sub a, rax; bswap a; ror a, 7";
    asm.arm64 = """
        mov x8, a
        lsr x8, x8, #1
        mov x9, #0x5555555555555555
        and x8, x8, x9
        sub a, a, x8
        rev a, a
        ror a, a, #7
        """;
    return a;
}
```

## the class spelled out in front of the word

asm.arm64, C# 14

```csharp
static int M(int a)
{
    AsmFoundation.InlineAssembly.asm = "add $$a, 1";
    return AsmFoundation.InlineAssembly.asm["lea eax, [a + 1]"] ?? a + 1;
}
```

```csharp
static int M(int a)
{
    AsmFoundation.InlineAssembly.asm = "add a, 1";
    AsmFoundation.InlineAssembly.asm.arm64 = "add a, a, #1";
    return AsmFoundation.InlineAssembly.asm["lea eax, [a + 1]"] ?? a + 1;
}
```
