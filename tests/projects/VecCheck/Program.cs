// VecCheck - calls vec_distance the way SQLite does, with SQLite's part played by this program.
//
// Every vector ends right before a page that cannot be read, so one byte read too many ends the
// process, which a run inside SQLite would never show. The distances are compared with the same sum in
// 64-bit C#. Prints one line and exits 0 when everything holds.
using System.Runtime.InteropServices;

internal static unsafe class VecCheck
{
    /// <summary>The longest vector, in floats: past several steps of both kernels, with every remainder.</summary>
    private const int Longest = 300;

    /// <summary>What the extension registered: the function SQLite would call for each row.</summary>
    private static delegate* unmanaged<void*, int, void**, void> distance;

    /// <summary>How the last call ended: "double", "null" or "error", and the number of the first.</summary>
    private static (string Kind, double Value) result;

    /// <summary>One sqlite3_value: a blob, or NULL when Data is null.</summary>
    private struct Value
    {
        /// <summary>The blob's bytes.</summary>
        public byte* Data;

        /// <summary>How many there are.</summary>
        public int Length;
    }

    /// <summary>Loads the extension, registers its function and runs the checks.</summary>
    /// <returns>0 when all of them hold, 1 with the first that did not.</returns>
    private static int Main()
    {
        nint library = NativeLibrary.Load("vec", typeof(VecCheck).Assembly, null);
        var init = (delegate* unmanaged<void*, byte**, void*, int>)NativeLibrary.GetExport(library, "sqlite3_vec_init");

        // sqlite3_api_routines with the six entries the extension uses, at their places in
        // sqlite3ext.h. The rest stay null: calling one of them would end the process.
        byte* api = (byte*)NativeMemory.AllocZeroed(2400);
        *(void**)(api + 360) = (delegate* unmanaged<void*, byte*, int, int, void*, void*, void*, void*, int>)&CreateFunction;
        *(void**)(api + 632) = (delegate* unmanaged<void*, double, void>)&ResultDouble;
        *(void**)(api + 640) = (delegate* unmanaged<void*, byte*, int, void>)&ResultError;
        *(void**)(api + 672) = (delegate* unmanaged<void*, void>)&ResultNull;
        *(void**)(api + 816) = (delegate* unmanaged<Value*, byte*>)&ValueBlob;
        *(void**)(api + 824) = (delegate* unmanaged<Value*, int>)&ValueBytes;
        byte* error = null;
        if (init((void*)0xdb, &error, api) != 0 || distance == null) return Fail("the extension did not register vec_distance");

        byte* left = Room(), right = Room();
        var random = new Random(1);
        double worst = 0;
        for (int length = 1; length <= Longest; length++)
        {
            float[] a = Floats(random, length), b = Floats(random, length);
            Call(Put(left, a), Put(right, b));
            double want = Math.Sqrt(a.Zip(b, (x, y) => (double)(x - y) * (x - y)).Sum());
            if (result.Kind != "double") return Fail($"{length} floats: {result.Kind}, not a number");
            worst = Math.Max(worst, Math.Abs(result.Value - want) / want);
        }

        // 32-bit sums of up to 300 terms: seven digits is what they can hold.
        if (worst > 1e-6) return Fail($"a distance is wrong by {worst:e1} of its value");

        Value none = default, one = Put(left, [1f]), two = Put(right, [1f, 2f]);
        foreach ((Value first, Value second, string want) in new[] { (none, one, "null"), (one, none, "null"), (one, two, "error"), (two, one, "error") })
        {
            Call(first, second);
            if (result.Kind != want) return Fail($"{first.Length} and {second.Length} bytes: {result.Kind}, not {want}");
        }

        Console.WriteLine($"{Longest} lengths right to {worst:e1}; no byte read past a vector; NULL and unequal lengths as documented ({RuntimeInformation.RuntimeIdentifier})");
        return 0;
    }

    /// <summary>Says what went wrong.</summary>
    /// <param name="message">The check that failed.</param>
    /// <returns>The exit status, 1.</returns>
    private static int Fail(string message)
    {
        Console.Error.WriteLine($"FAILED: {message}");
        return 1;
    }

    /// <summary>One row's call, as SQLite makes it: a context, two arguments, their addresses.</summary>
    /// <param name="a">The first vector.</param>
    /// <param name="b">The second.</param>
    private static void Call(Value a, Value b)
    {
        void** arguments = stackalloc void*[2] { &a, &b };
        result = ("nothing", 0);
        distance((void*)0xc0, 2, arguments);
    }

    /// <summary>Random numbers from -1 to 1.</summary>
    /// <param name="random">Their source.</param>
    /// <param name="count">How many.</param>
    /// <returns>The numbers.</returns>
    private static float[] Floats(Random random, int count) => [.. Enumerable.Range(0, count).Select(_ => random.NextSingle() * 2 - 1)];

    /// <summary>A page to write on, followed by one that may not be touched.</summary>
    /// <returns>Where the second one begins: the end of every vector.</returns>
    /// <exception cref="InvalidOperationException">The system refused to close the page.</exception>
    private static byte* Room()
    {
        nuint page = (nuint)Environment.SystemPageSize;
        byte* room = (byte*)NativeMemory.AlignedAlloc(2 * page, page);
        bool closed = OperatingSystem.IsWindows() ? VirtualProtect(room + page, page, 1, out _) != 0 : MemoryProtect(room + page, page, 0) == 0;
        return closed ? room + page : throw new InvalidOperationException("the page could not be closed");
    }

    /// <summary>Copies a vector to the end of a room.</summary>
    /// <param name="end">What <see cref="Room"/> returned.</param>
    /// <param name="floats">The vector.</param>
    /// <returns>It as SQLite would hold it.</returns>
    private static Value Put(byte* end, float[] floats)
    {
        int bytes = floats.Length * sizeof(float);
        floats.CopyTo(new Span<float>(end - bytes, floats.Length));
        return new Value { Data = end - bytes, Length = bytes };
    }

    /// <summary>sqlite3_create_function: keeps the function and checks how it was asked for.</summary>
    /// <returns>0, SQLITE_OK, or 1 when an argument is not what the extension means to pass.</returns>
    [UnmanagedCallersOnly]
    private static int CreateFunction(void* db, byte* name, int arguments, int flags, void* data, void* function, void* step, void* final)
    {
        bool right = (nint)db == 0xdb && Marshal.PtrToStringUTF8((nint)name) == "vec_distance" && arguments == 2
            && flags == (1 | 0x800 | 0x200000) && data == null && step == null && final == null;
        distance = right ? (delegate* unmanaged<void*, int, void**, void>)function : null;
        return right ? 0 : 1;
    }

    /// <summary>sqlite3_result_double.</summary>
    [UnmanagedCallersOnly]
    private static void ResultDouble(void* context, double value) => result = ((nint)context == 0xc0 ? "double" : "a lost context", value);

    /// <summary>sqlite3_result_error: -1 is "up to the zero byte".</summary>
    [UnmanagedCallersOnly]
    private static void ResultError(void* context, byte* message, int length) =>
        result = ((nint)context == 0xc0 && length == -1 && Marshal.PtrToStringUTF8((nint)message)!.Contains("differ in length") ? "error" : "a wrong error", 0);

    /// <summary>sqlite3_result_null.</summary>
    [UnmanagedCallersOnly]
    private static void ResultNull(void* context) => result = ((nint)context == 0xc0 ? "null" : "a lost context", 0);

    /// <summary>sqlite3_value_blob.</summary>
    [UnmanagedCallersOnly]
    private static byte* ValueBlob(Value* value) => value->Data;

    /// <summary>sqlite3_value_bytes.</summary>
    [UnmanagedCallersOnly]
    private static int ValueBytes(Value* value) => value->Length;

    /// <summary>Windows: 1 is PAGE_NOACCESS.</summary>
    [DllImport("kernel32", ExactSpelling = true)]
    private static extern int VirtualProtect(void* address, nuint size, uint protection, out uint old);

    /// <summary>Linux and macOS: 0 is PROT_NONE.</summary>
    [DllImport("libc", EntryPoint = "mprotect", ExactSpelling = true)]
    private static extern int MemoryProtect(void* address, nuint size, int protection);
}
