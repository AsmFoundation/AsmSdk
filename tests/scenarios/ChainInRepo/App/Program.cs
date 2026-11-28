// The app inside the repository: 84 is 42 through the C# wrapper plus 42 through the F# one.
int sum = Chain.Level3.Level3Api.Sum(40, 2);
System.Console.WriteLine($"in repo: chain: {sum}");
return sum == 84 ? 0 : 1;
