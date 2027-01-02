using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Microsoft.Data.Sqlite;

namespace Night;

/// <summary>
/// Three ways to teach SQLite the function <c>vec_distance(a, b)</c>, the distance between two blobs of 32-bit numbers: the library written in
/// assembly, a C# lambda, and C# that talks to SQLite without .NET's help. They find the same names; <c>race</c> times them.
/// </summary>
static unsafe class Distance
{
    /// <summary>The versions, the slowest first.</summary>
    public static readonly string[] Versions = ["lambda", "pointers", "assembly"];

    /// <summary>Gives an open database the function.</summary>
    /// <param name="database">The database.</param>
    /// <param name="version">One of <see cref="Versions"/>.</param>
    /// <exception cref="SqliteException">SQLite refused the function.</exception>
    /// <exception cref="FileNotFoundException">The library is not where the build puts it.</exception>
    /// <exception cref="ArgumentException">There is no such version.</exception>
    public static void Teach(SqliteConnection database, string version)
    {
        switch (version)
        {
            case "lambda":
                database.CreateFunction("vec_distance",
                    (byte[] a, byte[] b) => Between(a, b));
                break;
            case "pointers":
                const int utf8 = 1, deterministic = 0x800;
                fixed (byte* name = "vec_distance"u8)
                {
                    int result = sqlite3_create_function_v2(database.Handle!.DangerousGetHandle(), name, 2, utf8 | deterministic, 0, &Called, null, null, null);
                    if (result != 0) throw new SqliteException("SQLite refused vec_distance.", result);
                }
                break;
            case "assembly":
                database.EnableExtensions();
                database.LoadExtension(FindLibrary("vec"));
                break;
            default:
                throw new ArgumentException($"There is no version {version}.", nameof(version));
        }
    }

    /// <summary>The distance as a plain loop: for the lambda, whose two arrays are copies of SQLite's blobs.</summary>
    /// <returns>How far apart the two are.</returns>
    /// <exception cref="ArgumentException">They differ in length.</exception>
    static double Between(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) throw new ArgumentException("vec_distance: the two vectors differ in length");
        ReadOnlySpan<float> x = MemoryMarshal.Cast<byte, float>(a), y = MemoryMarshal.Cast<byte, float>(b);
        float sum = 0;
        for (int i = 0; i < x.Length; i++) sum += (x[i] - y[i]) * (x[i] - y[i]);
        return MathF.Sqrt(sum);
    }

    /// <summary>C# at its fastest: SQLite calls this directly, and it reads the blobs where they are, 32 numbers a step, as the assembly does.</summary>
    /// <param name="context">Takes the result.</param>
    /// <param name="count">Two.</param>
    /// <param name="values">The two arguments.</param>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Called(nint context, int count, nint* values)
    {
        float* a = (float*)sqlite3_value_blob(values[0]);
        int length = sqlite3_value_bytes(values[0]);
        float* b = (float*)sqlite3_value_blob(values[1]);
        if (a == null || b == null)
        {
            sqlite3_result_null(context);
            return;
        }
        if (sqlite3_value_bytes(values[1]) != length)
        {
            fixed (byte* message = "vec_distance: the two vectors differ in length"u8) sqlite3_result_error(context, message, -1);
            return;
        }

        int numbers = length / 4, i = 0;
        float sum = 0;
        if (numbers >= 32 && Vector256.IsHardwareAccelerated)
        {
            // Four sums at once, because a multiply-add takes four cycles and two can begin in each.
            Vector256<float> sum0 = default, sum1 = default, sum2 = default, sum3 = default;
            for (; i <= numbers - 32; i += 32)
            {
                Vector256<float> d0 = Vector256.Load(a + i) - Vector256.Load(b + i), d1 = Vector256.Load(a + i + 8) - Vector256.Load(b + i + 8);
                Vector256<float> d2 = Vector256.Load(a + i + 16) - Vector256.Load(b + i + 16), d3 = Vector256.Load(a + i + 24) - Vector256.Load(b + i + 24);
                sum0 = Vector256.MultiplyAddEstimate(d0, d0, sum0);
                sum1 = Vector256.MultiplyAddEstimate(d1, d1, sum1);
                sum2 = Vector256.MultiplyAddEstimate(d2, d2, sum2);
                sum3 = Vector256.MultiplyAddEstimate(d3, d3, sum3);
            }
            sum = Vector256.Sum(sum0 + sum1 + (sum2 + sum3));
        }
        for (; i < numbers; i++) sum += (a[i] - b[i]) * (a[i] - b[i]);
        sqlite3_result_double(context, MathF.Sqrt(sum));
    }

    // SQLite's own functions. They do little and never wait, so .NET need not prepare for a pause while they run, which makes the calls cheap.
    [DllImport("e_sqlite3", CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_create_function_v2(nint database, byte* name, int arguments, int flags, nint app, delegate* unmanaged[Cdecl]<nint, int, nint*, void> function, void* step, void* final, void* destroy);
    [DllImport("e_sqlite3", CallingConvention = CallingConvention.Cdecl), SuppressGCTransition]
    static extern nint sqlite3_value_blob(nint value);
    [DllImport("e_sqlite3", CallingConvention = CallingConvention.Cdecl), SuppressGCTransition]
    static extern int sqlite3_value_bytes(nint value);
    [DllImport("e_sqlite3", CallingConvention = CallingConvention.Cdecl), SuppressGCTransition]
    static extern void sqlite3_result_double(nint context, double result);
    [DllImport("e_sqlite3", CallingConvention = CallingConvention.Cdecl), SuppressGCTransition]
    static extern void sqlite3_result_null(nint context);
    [DllImport("e_sqlite3", CallingConvention = CallingConvention.Cdecl)]
    static extern void sqlite3_result_error(nint context, byte* message, int length);

    /// <summary>
    /// The full path of a native library that came with the build, found where the .NET host itself looks: beside the program, or under
    /// runtimes/&lt;rid&gt;/native/. SQLite opens the file itself and knows nothing of .NET's folders.
    /// </summary>
    /// <param name="name">The library's name without its platform's prefix and extension.</param>
    /// <returns>The path. SQLite takes the entry point's name, sqlite3_vec_init, from the file's.</returns>
    /// <exception cref="FileNotFoundException">The build holds no such library for this platform.</exception>
    static string FindLibrary(string name)
    {
        string file = OperatingSystem.IsWindows() ? $"{name}.dll" : OperatingSystem.IsMacOS() ? $"lib{name}.dylib" : $"lib{name}.so";
        string folders = AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? AppContext.BaseDirectory;
        return folders.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Select(folder => Path.Combine(folder, file)).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException($"{file} for {RuntimeInformation.RuntimeIdentifier} is not in {folders}");
    }
}
