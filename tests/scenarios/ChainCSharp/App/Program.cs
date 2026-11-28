// The app at the top of the C# chain: prints what the asm code three packages down computes, and
// exits with 0 when it is right.
int sum = Chain.Level3.Api.Add(40, 2);
System.Console.WriteLine($"chain: {sum}");
return sum == 42 ? 0 : 1;
