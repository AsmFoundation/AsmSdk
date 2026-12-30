; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
ASM0201 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: Unknown instruction
ASM0202 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: Unknown name
ASM0203 | AsmFoundation.InlineAssembly | Warning | AsmAnalyzer: The register belongs to the system
ASM0204 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: Different sizes
ASM0205 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: The text stands where it cannot work
ASM0206 | AsmFoundation.InlineAssembly | Warning | AsmAnalyzer: Other CPUs
ASM0207 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: No text above
ASM0208 | AsmFoundation.InlineAssembly | Warning | AsmAnalyzer: The change is lost
ASM0209 | AsmFoundation.InlineAssembly | Warning | AsmAnalyzer: Nothing has set it yet
ASM0210 | AsmFoundation.InlineAssembly | Warning | AsmAnalyzer: No result
ASM0211 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: ret cannot end this method
ASM0212 | AsmFoundation.InlineAssembly | Warning | AsmAnalyzer: Variable or register
ASM0213 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: The index is too narrow
ASM0214 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: The stack has moved
ASM0215 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: The stack is no multiple of 16
ASM0216 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: Whose ret is it
ASM0218 | AsmFoundation.InlineAssembly | Warning | AsmAnalyzer: The result is cut
ASM0219 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: The text cannot stand inside
ASM0220 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: A C# function is called
ASM0221 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: No translation for Windows
ASM0222 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: No translation for ARM64
ASM0223 | AsmFoundation.InlineAssembly | Warning | AsmAnalyzer: Some systems run only a part
ASM0224 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: Below the stack pointer
ASM0227 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: The build step comes too early for the text
ASM0228 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: The variable may have no value
ASM0290 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: No register holds it
ASM0291 | AsmFoundation.InlineAssembly | Error | AsmAnalyzer: Too many values
ASM0299 | AsmFoundation.InlineAssembly | Warning | AsmAnalyzer: A check has failed
