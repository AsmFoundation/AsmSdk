// A consumer of the packed chain: the same 84, from packages this time.
int sum = Chain.Level3.Level3Api.Sum(40, 2);
System.Console.WriteLine($"by version: chain: {sum}");
return sum == 84 ? 0 : 1;
