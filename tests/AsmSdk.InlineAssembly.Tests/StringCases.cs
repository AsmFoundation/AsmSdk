namespace AsmSdk.InlineAssembly.Tests;

/// <summary>Every kind of string that C# has, with the assembly that it means.</summary>
/// <remarks>The reader works on the file's own characters, because its marks have to stand there, but the assembler has to get what C# would have given it.</remarks>
internal static class StringCases
{
    /// <summary>
    /// The text's word, the string as it stands in the file, the lines that the assembler gets, and the text's words as they stand in the file.
    /// Here a line ends with ¶, a tab is ⇥, and a hole is its C# between ⟨ and ⟩.
    /// </summary>
    public static readonly (string Cpu, string Literal, string Lines, string Words)[] All =
    [
        ("x64", """ "add a, b" """, "add a, b", "add|a|,|b"),
        ("x64", """ "" """, "", ""),
        // One line is parted at its semicolons, but not inside quotes. NASM has three kinds of them.
        ("x64", """ "mov eax, a; add a, eax" """, "mov eax, a¶ add a, eax", "mov|eax|,|a|add|a|,|eax"),
        ("x64", """ "db ';', `a;b`; dec a" """, "db ';', `a;b`¶ dec a", "db|';'|,|`a;b`|dec|a"),
        ("arm64", """ "add a, a, 1; sub a, a, 1 // it's; more" """, "add a, a, 1¶ sub a, a, 1 // it's; more", "add|a|,|a|,|1|sub|a|,|a|,|1|// it's; more"),
        ("arm64", """ ".ascii \"a;b//\"; add a, a, 1" """, """.ascii "a;b//"¶ add a, a, 1""", """.ascii|\"a;b//\"|add|a|,|a|,|1"""),
        // Who comes from GCC writes the ends of the lines himself.
        ("x64", """ "mov eax, a ; first\n\tadd a, eax\r\n\tdec a\n" """, "mov eax, a ; first¶⇥add a, eax¶⇥dec a", "mov|eax|,|a|; first|add|a|,|eax|dec|a"),
        ("x64", """ "db \"a\\b\", '\x41\u0042', 0" """, """db "a\b", 'AB', 0""", """db|\"a\\b\"|,|'\x41\u0042'|,|0"""),
        ("x64", """ "\u0061dd a, \x31" """, "add a, 1", """\u0061dd|a|,|\x31"""),
        ("arm64", """ ".macro twice n\nadd v\\n\\().4s, v\\n\\().4s, v\\n\\().4s\n.endm\ntwice 0" """, """.macro twice n¶add v\n\().4s, v\n\().4s, v\n\().4s¶.endm¶twice 0""", """.macro|twice|n|add|v\\n\\().4s|,|v\\n\\().4s|,|v\\n\\().4s|.endm|twice|0"""),
        // @"...": a quote is written twice, and nothing else has a second meaning.
        ("x64", """" @"db ""a;b"", 'c\n', 0" """", """db "a;b", 'c\n', 0""", """"db|""a;b""|,|'c\n'|,|0""""),
        ("x64", "@\"db 1, \"\"it\"\"\"", "db 1, \"it\"", "db|1|,|\"\"it\"\""),
        ("x64", "@\"\r\n  mov eax, a ; \"\"it\"\"\r\n  add a, eax\r\n\"", "¶  mov eax, a ; \"it\"¶  add a, eax", "mov|eax|,|a|; \"\"it\"\"|add|a|,|eax"),
        // Holes, and the braces that are none.
        ("x64", """ $"add {a}, {b + 1}; dec {a}" """, "add ⟨a⟩, ⟨b + 1⟩¶ dec ⟨a⟩", "add|{a}|,|{b + 1}|dec|{a}"),
        ("arm64", """ $"ld1 {{v0.4s}}, [{p}]; add x9, {p}, 1" """, "ld1 {v0.4s}, [⟨p⟩]¶ add x9, ⟨p⟩, 1", "ld1|{{|v0.4s|}}|,|[|{p}|]|add|x9|,|{p}|,|1"),
        ("x64", """" $@"db ""{{"", 0; add {a}, 1" """", """db "{", 0¶ add ⟨a⟩, 1""", """"db|""{{""|,|0|add|{a}|,|1""""),
        ("x64", """ $"\tadd {(a > 0 ? "x;y".Length : b)}, 1\n\tret" """, """⇥add ⟨(a > 0 ? "x;y".Length : b)⟩, 1¶⇥ret""", """add|{(a > 0 ? "x;y".Length : b)}|,|1|ret"""),
        // Raw strings mean what they show.
        ("x64", """" """db "a", '\n', 0; dec a""" """", """db "a", '\n', 0¶ dec a""", """db|"a"|,|'\n'|,|0|dec|a"""),
        ("x64", "\"\"\"\r\n  mov eax, a ; one; two\r\n\r\n  add a, eax\r\n  \"\"\"", "  mov eax, a ; one; two¶¶  add a, eax", "mov|eax|,|a|; one; two|add|a|,|eax"),
        ("arm64", """" $$"""ld1 {v0.4s}, [{{p}}]""" """", "ld1 {v0.4s}, [⟨p⟩]", "ld1|{|v0.4s|}|,|[|{{p}}|]"),
        ("x64", "$\"\"\"\n  add {a\n    + b}, 1\n  dec {a}\n  \"\"\"", "  add ⟨a\n    + b⟩, 1¶  dec ⟨a⟩", "add|{a\n    + b}|,|1|dec|{a}"),
    ];
}
