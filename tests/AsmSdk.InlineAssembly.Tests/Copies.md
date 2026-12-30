# Files whose copies are not simple

The compiler gets a copy of each file with assembly, in which C# stands for the texts. `GivenACopy.cs` makes the copy of every file below, and of every
file of the tour (`tests/projects/InlineTour`), with both kinds of line ends, and asks the same of all of them: each word outside of the texts is still
at its line and its column, a block is shown as a whole by a debugger, and other analyzers are heard as if there were no assembly at all.

What the texts do has no meaning. Here a text shares its lines with other C#, or stands among directives.

## Statements on a line of their own

```csharp
static class C
{
    static int M(int a, int b)
    {
        asm = "add a, b";
        asm = "\n        add a, b\n    ";
        asm = """
            add a, b
            sub a, b
            """;

        return a;
    }
}
```

## A body on one line

```csharp
static class C { static int M(int a, int b) { asm = "add a, b"; return a + b; } static int N(int a) => a; }
```

## Code in front and behind

```csharp
static class C
{
    static int M(int a, int b)
    {
        if (a > b) asm = "add a, b";
        else asm = "sub a, b";
        for (int i = 0; i < b; i++) asm = "inc a"; a--;
        a++; asm = "inc a"; a--; asm = "dec b"; b++;
        asm = """
            add a, b
            """; a++; b++;
        switch (a) { case 1: asm = "inc a"; break; default: b++; break; }
        switch (b)
        {
            case 1: asm = "inc a"; break;
            case 2:
                asm = "inc b"; break;
        }
        do asm = "dec b"; while (b > 0);
        string s = """
            text
            """; asm = "inc a"; string t = """
            asm = "nop";
            """;
        return a + s.Length + t.Length;
    }
}
```

## Remarks behind a text

```csharp
static class C
{
    static int M(int a, int b)
    {
        asm = "add a, b"; // the sum
        asm = "add a, b"; /* the sum */
        asm = "add a, b"; /* the sum */ a++;
        asm = "add a, b"; /* the sum
                             goes on */ a++;
        asm = "add a, b"; /* one */ /* two */
        return a;
    }
}
```

## All of a method

```csharp
using System;
static class C
{
    static int s_n;
    static void M(ref int a) => asm = "inc a"; static void N(ref int b)
        => asm = "dec b";
    static int P { get => s_n; set => asm = $"mov {s_n}, {value}"; }
    static int Run(int n) { Action both = () => asm = "add n, 2"; both(); Call(() => asm = "inc n", n); return n; }
    static void Call(Action what, int n) => what();
}
```

## Values

```csharp
static class C
{
    static int s_n;
    static int Next() => ++s_n;
    static int M(int a, int b)
    {
        int c = asm["lea eax, [a + b]"] ?? a + b, d = asm["mov eax, b"] ?? b;
        int e = asm["""
            lea eax, [a + b]
            """] ?? a + b + c + d;
        int f = asm[$"mov eax, {Next()}; add eax, {b}"] ?? Next() + b + e, g = f;
        string s = $"{asm["lea eax, [a + b]"] ?? a + b} and {asm[$"mov eax, {Next()}"] ?? Next()} and {g}";
        string t = $"""
            {asm["""
                lea eax, [a + b]
                """] ?? a + b} and {g}
            """;
        return asm[$"mov eax, {asm["lea eax, [a + b]"] ?? a + b}; add eax, eax"] ?? 2 * (a + b) + s.Length + t.Length;
    }
}
```

## Questions

```csharp
static class C
{
    static int M(int a, int b)
    {
        asm.x64 = "add a, b";
        if (asm.skipped) a += b;
        asm.x64 = "add a, b";
        if (!asm.skipped) return a; else a += b;
        asm.x64 = "add a, b";
        return asm.skipped ? a + b : a;
    }
}
```

## Inside of a string with holes

```csharp
using System;
static class C
{
    static int Call(Func<int> what) => what();
    static string M(int a)
    {
        int before = a; string s = $"{Call(() => { asm = "inc a"; return a; })} and {a}"; before++;
        string t = $"""
            {Call(() =>
            {
                asm = "inc a";
                return a;
            })} and {a}
            """; before++;
        return s + t + before;
    }
}
```

## The stack is used

```csharp
static class C
{
    static int M(int a, int b)
    {
        asm = "push rax; add a, b; pop rax";
        return a;
    }
    static int N(int a, int b) {
        asm = "push rax; add a, b; pop rax"; return a; }
    static int O(int a, int b) { asm = "push rax; add a, b; pop rax"; return a; }
    static int P(int a, int b) { // a remark
        asm = "push rax; add a, b; pop rax"; return a; }
    static void Q(ref int a) => asm = "push rax; inc a; pop rax";
}
```

## A program

```csharp
int a = 1, b = 2;
asm = "push rax; add a, b; pop rax";
return a;
```

## A program that is nothing but texts

```csharp
asm = "push rax; pop rax";
asm = "push rax; pop rax";
```

## Pragmas

```csharp
static class C
{
    static int M(int a, int b)
    {
        asm = "inc a";
#pragma warning disable X0001, CS0219
        int unused = 5; asm = "inc a"; a++;
        asm = "inc a";
        a++;
#pragma warning restore X0001
        a++; asm = "inc a"; a++;
#pragma warning disable
        a++; asm = "inc a"; a++;
        asm = "inc a";
        a++;
#pragma warning restore 0219, X0001
        a++;
        asm = "inc a";
        a++;
#pragma warning restore
        asm =
#pragma warning disable X0001
            "inc a";
        a++;
        return a;
    }
}
```

## Conditions between the words

```csharp
#define SOME
static class C
{
    static int M(int a, int b)
    {
        asm =
#if SOME
            "add a, b"
#else
            "sub a, b"
#endif
            ; a++;
#if SOME
        asm = "add a, b"
#else
        asm = "sub a, b"
#endif
            ;
        b++;
        return a + b;
    }
}
```

## Lines that are said to be others

```csharp
static class C
{
    static int M(int a, int b)
    {
#line 100 "grammar.y"
        asm = "add a, b"; a++;
        a++;
#line hidden
        asm = "add a, b"; a++;
        a++;
#line (7, 8) - (9, 10) 12 "folder/page.razor"
        a++; b++; asm = "add a, b"; a++;
        a++; asm = "add a, b";
        a++;
#line default
        a++; asm = "add a, b"; a++;
        a++;
#pragma checksum "grammar.y" "{8829d00f-11b8-4213-878b-770e8597ac16}" "00"
        return a;
    }
}
```

## Tabs

```csharp
static class C
{
	static int M(int a, int b)
	{
		if (a > 0) asm = "add a, b"; a++;
		asm = "add a, b";
		return a;
	}
}
```
