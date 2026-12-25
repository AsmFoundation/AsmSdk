// trace - sorts sixteen numbers in assembly and draws the way each one took through the registers.
//
//   dotnet run --project samples/Tracer/App
//
// It does so twice. ../Slip is the routine of ../Sort with one wrong digit, and its picture shows where that
// digit loses four of the numbers.
using Samples.Tracing;

int[] numbers = [391, 827, 104, 655, 512, 230, 968, 47, 743, 318, 86, 599, 902, 175, 460, 281];
foreach (string library in (string[])["sort", "slip"])
{
    Trace trace = Trace.Of(library, "sort16", numbers);
    trace.Save(library + ".html");
    Console.WriteLine($"{library}: {trace.Recording.Length} instructions, {trace.Arrived} of {numbers.Length} numbers arrived: {library}.html");
    foreach (string mistake in trace.Mistakes) Console.WriteLine("      " + mistake);
}
