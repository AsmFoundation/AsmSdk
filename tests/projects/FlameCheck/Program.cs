// FlameCheck - a program whose calls are known in advance, to hold the notes of samples/Flame's profiler against.
// ExampleGalleryTests runs it under the profiler and compares.
using System.Diagnostics;
using System.Runtime.CompilerServices;

// 1. A count that arithmetic gives: Fib(20) makes 21,891 calls of itself.
Console.WriteLine($"fib {Tree.Fib(20)}");

// 2. The open calls as .NET itself lists them, from the bottom of ten nested ones.
Tree.Nest(10);

// 3. Exceptions. One ends four calls at once, so that none of them returns. Another ends three that clean up on
//    the way out, each with a call of its own.
try
{
    Tree.Throws(3);
}
catch (InvalidOperationException)
{
    Console.WriteLine("caught");
}

Tree.After();
try
{
    Tree.Cleans(2);
}
catch (InvalidOperationException)
{
    Tree.After();
}

// 4. Four threads at the same time, each with a thousand calls of its own.
Thread[] threads = [.. Enumerable.Range(0, 4).Select(_ => new Thread(Tree.Thousand))];
foreach (Thread thread in threads) thread.Start();
foreach (Thread thread in threads) thread.Join();

// 5. A program that this one starts. It inherits the variables that name the profiler and its file, and may not
//    write over the notes of this one.
if (args.Length == 0)
{
    using Process child = Process.Start(Environment.ProcessPath!, [typeof(Tree).Assembly.Location, "child"]);
    child.WaitForExit();
    Console.WriteLine($"child {child.ExitCode}");
}

/// <summary>Methods whose number of calls is known. None may be inlined, or it would not be called.</summary>
internal static class Tree
{
    /// <summary>The Fibonacci number, the slow way.</summary>
    /// <param name="n">0 or more.</param>
    /// <returns>The n-th number.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Fib(int n) => n < 2 ? n : Fib(n - 1) + Fib(n - 2);

    /// <summary>Calls itself and prints, at the bottom, the open calls as .NET lists them. The notes must have the same ones.</summary>
    /// <param name="depth">How many calls are still to come.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Nest(int depth)
    {
        if (depth > 0)
        {
            Nest(depth - 1);
            GC.KeepAlive(depth);                        // something to do after the call, so that it is no tail call
        }
        else
        {
            Console.WriteLine("stack " + string.Join(" < ", new StackTrace().GetFrames().Select(f => f.GetMethod()!).Select(m => $"{m.DeclaringType}.{m.Name}")));
        }
    }

    /// <summary>Calls itself, and ends all of these calls by one exception.</summary>
    /// <param name="depth">How many calls are still to come before it throws.</param>
    /// <exception cref="InvalidOperationException">Always.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Throws(int depth)
    {
        if (depth == 0) throw new InvalidOperationException();
        Throws(depth - 1);
        GC.KeepAlive(depth);
    }

    /// <summary>Calls itself, and ends all of these calls by one exception, on whose way out each of them makes a call.</summary>
    /// <param name="depth">How many calls are still to come before it throws.</param>
    /// <exception cref="InvalidOperationException">Always.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Cleans(int depth)
    {
        try
        {
            if (depth == 0) throw new InvalidOperationException();
            Cleans(depth - 1);
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>What <see cref="Cleans"/> calls while the exception passes through it.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Cleanup() => GC.KeepAlive(null);

    /// <summary>Runs after each exception. A reader that lost count would show it at the wrong depth.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void After() => GC.KeepAlive(null);

    /// <summary>What each of the four threads does.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Thousand()
    {
        for (int i = 0; i < 1000; i++) OnThread();
    }

    /// <summary>The call that the threads make at the same time.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnThread() => GC.KeepAlive(null);
}
