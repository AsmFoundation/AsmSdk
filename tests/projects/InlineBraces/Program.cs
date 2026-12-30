// Prints the results of texts in braces, parted by spaces, and then the line of an exception in one of them.
int n = 5, sum = 0;
asm { add n, 1 }
asm
{
    ; a loop: braces, quotes and semicolons in comments mean nothing } "
    mov     sum, 0
.next:
    add     sum, n
    dec     n
    jnz     .next
}
Console.Write($"{sum} ");

asm unix_x64 { mov sum, 100 } else { sum = 100; }
Console.Write($"{sum} ");

asm x64
{
    add     sum, 7
}
asm arm64
{
    .word   0xd503201f              // nop as a number: '}' and "{" in quotes and in comments are no braces
    ld1     {v0.4s}, [sp]           // but a register list has a pair of its own
    add     sum, sum, #7
}
else
{
    sum += 7;
}
Console.Write($"{sum} ");

if (sum > 1000) asm { mov sum, 1 }
else sum = -sum;
Console.WriteLine($"{sum} {Swapped(3, 4)}");

int[]? nothing = null;
try { Read(nothing); }
catch (NullReferenceException e) { Console.WriteLine(e.StackTrace!.Split('\n')[0].Trim()); }

static (int, int) Swapped(int a, int b)
{
    asm { xchg a, b }
    return (a, b);
}

static unsafe int Read(int[]? data)
{
    int first = 0;
    fixed (int* p = data)
        asm {
            mov first, [p]
        }
    return first;
}
