namespace AsmSdk.Tasks.Tests;

/// <summary>
/// API files (<c>&lt;library&gt;.api.json</c>, format 1) as AsmReadApi writes them from a library's
/// PROTO lines, for the tasks that read them: the C header, the merge across RIDs, the bindings.
/// </summary>
/// <remarks>
/// The shape is the one the end-to-end suite's builds write (for example
/// tests/projects/ApiStruct/obj/.../apistruct.api.json, read 2026-11-26), reduced to one
/// function, the asmlib template's <c>add_ints</c>.
/// </remarks>
internal static class ApiFiles
{
    /// <summary>
    /// The API file of the library "add" for one RID: <c>add_ints(a, b)</c>, whose return type
    /// a test can change to make two RIDs disagree.
    /// </summary>
    /// <param name="rid">The RID the file was written for.</param>
    /// <param name="returns">The C type add_ints returns ("int32_t" as the template declares it).</param>
    /// <param name="source">The source that declares it (add.asm for x64, add.s for ARM64).</param>
    /// <returns>The file's JSON.</returns>
    public static string AddInts(string rid, string returns = "int32_t", string source = "add.asm") => $$"""
        {
          "format": 1,
          "library": "add",
          "runtimeIdentifier": "{{rid}}",
          "functions": [
            {
              "name": "add_ints",
              "file": "add",
              "source": "{{source}}",
              "fast": false,
              "prototype": "{{returns}} add_ints(int32_t a, int32_t b)",
              "returns": { "base": "{{returns}}", "const": false, "pointers": 0 },
              "parameters": [
                { "name": "a", "type": { "base": "int32_t", "const": false, "pointers": 0 } },
                { "name": "b", "type": { "base": "int32_t", "const": false, "pointers": 0 } }
              ]
            }
          ]
        }
        """;
}
