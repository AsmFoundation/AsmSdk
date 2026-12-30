# Assembly inside C#

```csharp
uint crc = ~0u;
foreach (byte b in data) asm = "crc32 crc, b";
return ~crc;
```
