using System.Diagnostics;
using System.Runtime.InteropServices;

// The tour of AsmFoundation.Sdk.InlineAssembly: every place where a text can stand, every word, exceptions, calls and threads, compared with plain C#.
//   InlineTour              all of it once
//   InlineTour stress       a few seconds of texts on several threads while the garbage collector stops them all the time
//   InlineTour often        all of it a hundred times, until .NET has optimized every method in all of its steps
// It prints what is wrong and one line at the end, and exits with the number of failures.
int passed = 0, failed = 0;

// In the program itself, without a method around it: what somebody types first into a new project.
int first = 40, second = 2;
asm = "add first, second";
Check("the program itself", first, 42);
Check("a value with nothing behind it", (int)asm["mov eax, 1"]!, 1);

for (int round = args is ["often"] ? 100 : 1; round > 0; round--)
{
    Words.Run(Check);
    await Places.Run(Check);
    await Closures.Run(Check);
    await Values.Run(Check);
    // Where the texts are only called, .NET makes no exception of what the CPU stops in them, and the process ends.
    if (asm.running.Contains("inside")) await Faults.Run(Check);
    Calls.Run(Check);
    Vectors.Run(Check);
}
if (args is ["stress"] && asm.running.Contains("inside")) Check("mistakes while the garbage collector works", Threads.Stress(TimeSpan.FromSeconds(4)), 0L);
TimeSpan waited = Threads.Waits();
Check($"a collection need not wait for a loop of texts, and waited {waited.TotalMilliseconds:0} ms", waited < TimeSpan.FromSeconds(2), true);

(int placed, int called) = AsmFoundation.Generated.AsmInside.Done;
Console.WriteLine($"{passed} passed, {failed} failed on {RuntimeInformation.RuntimeIdentifier} with {RuntimeInformation.FrameworkDescription}; {asm.running}, {called} places called{(called > 0 ? $", the last one text {AsmFoundation.Generated.AsmInside.Missed}" : "")}{(placed > 0 ? "" : ", none inside")}");
return failed;

// Compares a result with what plain C# gives.
void Check(string name, object? found, object? expected)
{
    if (Equals(found, expected)) { passed++; return; }
    failed++;
    Console.WriteLine($"FAIL {name}: {found ?? "null"} instead of {expected ?? "null"}");
}

/// <summary>Texts on several threads, and a garbage collector that wants to stop them.</summary>
internal static unsafe class Threads
{
    /// <summary>Runs texts of several kinds on four threads while another one collects without a pause.</summary>
    /// <param name="time">How long.</param>
    /// <returns>How many results were wrong.</returns>
    public static long Stress(TimeSpan time)
    {
        long wrong = 0;
        var clock = Stopwatch.StartNew();
        Thread[] threads = [.. Enumerable.Range(1, 4).Select(seed => new Thread(() =>
        {
            for (int i = seed; clock.Elapsed < time; i += 7)
            {
                // Things that the collector moves live across the texts.
                string text = $"{i}";
                int[] data = [i, i + 1, i + 2];
                if (Sum(data) != 3L * i + 3 || Stack(i) != 4L * i || (i % 1000 == seed && Divide(i, 0) != -1) || Divide(i, 1) != i || text != $"{i}" || data[2] != i + 2) Interlocked.Increment(ref wrong);
            }
        }))];
        foreach (Thread thread in threads) thread.Start();
        while (clock.Elapsed < time)
        {
            GC.Collect(GC.CollectionCount(0) % 10 == 0 ? 2 : 0, GCCollectionMode.Forced, blocking: true, compacting: true);
            _ = new byte[1000];
        }
        foreach (Thread thread in threads) thread.Join();
        return wrong;
    }

    /// <summary>How long a few collections take while another thread runs one text after the other.</summary>
    /// <returns>The time for five of them.</returns>
    public static TimeSpan Waits()
    {
        while (true)
        {
            using var ready = new ManualResetEventSlim();
            bool stop = false;
            int result = 0;
            var thread = new Thread(() =>
            {
                int n = 0;
                ready.Set();
                while (!Volatile.Read(ref stop)) asm = "inc n; imul n, 3";
                result = n;
            });
            thread.Start();
            ready.Wait();
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 5; i++) GC.Collect();
            TimeSpan time = clock.Elapsed;
            Volatile.Write(ref stop, true);
            thread.Join();
            // On a busy computer the other thread may be put aside before its loop has begun. Then nothing was measured.
            if (result != 0) return time;
        }
    }

    /// <summary>A loop over pinned memory.</summary><param name="data">Three numbers.</param><returns>Their sum.</returns>
    private static long Sum(int[] data)
    {
        long sum = 0;
        nint n = data.Length;
        fixed (int* p = data)
            asm = """
                .next:
                    movsxd  rax, dword [p + n*4 - 4]
                    add     sum, rax
                    dec     n
                    jnz     .next
                """;
        return sum;
    }

    /// <summary>A text that moves the stack and has a subroutine.</summary><param name="n">Any number.</param><returns>Four times as much.</returns>
    private static long Stack(long n)
    {
        asm = """
                push    n
                call    .twice
                add     n, [rsp]
                add     n, [rsp]
                pop     rax
                jmp     .end
            .twice:
                add     n, n
                ret
            .end:
            """;
        return n;
    }

    /// <summary>A division that may throw.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The quotient; -1 for a division by zero.</returns>
    private static int Divide(int a, int b)
    {
        try { asm = "mov eax, a; cdq; idiv b; mov a, eax"; }
        catch (DivideByZeroException) { return -1; }
        return a;
    }
}
