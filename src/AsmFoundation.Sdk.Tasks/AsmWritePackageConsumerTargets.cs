using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AsmFoundation.Sdk.Bindings;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace AsmFoundation.Sdk.Tasks;

/// <summary>
/// Writes buildTransitive/&lt;nuget-tfm&gt;/&lt;id&gt;.targets for a package that carries asm native
/// libraries (an asm package, or a .NET package that embeds its asm references): the
/// BinariesCopyPath support for the .NET projects that reference the package.
/// </summary>
/// <remarks>
/// <para>
/// Why in the package, and in plain MSBuild: an asm package deliberately does not depend on
/// AsmFoundation.Sdk (a consumer on an older SDK would fail restore with NU1605), so its .NET
/// consumers do not have the SDK's consumer targets or its task assembly. The targets therefore
/// do everything with MSBuild alone, and only for their own package (every name is suffixed with
/// the package id), so two packages built with different SDK versions never step on each other.
/// </para>
/// <para>
/// What they do, only when the PackageReference has BinariesCopyPath or the project sets the
/// property (otherwise NuGet's own layout stays): validate the value (ASM0043, the SDK's code);
/// after ResolvePackageAssets, move the package's native files (RuntimeTargetsCopyLocalItems of
/// a portable build, NativeCopyLocalItems of a RID-specific one) by setting
/// DestinationSubDirectory and DestinationSubPath. The .NET SDK copies them there for build and
/// publish, and the .NET 11 SDK writes the place into deps.json as "localPath", which the host
/// loads from. The .NET 10 SDKs leave localPath out (measured 2026-12-04 with 10.0.101 and
/// 10.0.404; an earlier note here said otherwise, read from a C# app that loaded through its
/// generated loader), so the package's targets write it there themselves
/// (<see cref="AppendDepsLocalPaths"/>). Two files on one path stop the build (ASM0044). In a
/// C# project for .NET 5 or later, a fallback loader (see NativeLoaderSource) covers NativeAOT,
/// which reads no deps.json.
/// </para>
/// <para>
/// And in dotnet pack of a .NET library that takes the package with PrivateAssets="all": the
/// package's native files go into the library's package (see AppendEmbedding), since a private
/// reference flows to none of the library's users.
/// </para>
/// <para>
/// The C# bindings (AppendBindings): the tokens of the baseline NuGet compiles into a consumer for
/// .NET 7 or later, the switch to the generator, and below .NET 7, where a consumer gets no
/// bindings, the check that turns a use of them into ASM0151 instead of a bare compiler error.
/// </para>
/// <para>Error: ASM0061 (the file cannot be written).</para>
/// </remarks>
public sealed class AsmWritePackageConsumerTargets : Task
{
    /// <summary>The package id.</summary>
    [Required]
    public string PackageId { get; set; } = "";

    /// <summary>The package version, for the header.</summary>
    public string PackageVersion { get; set; } = "";

    /// <summary>The SDK that writes it, for the header ("AsmFoundation.Sdk 0.3.0").</summary>
    public string Origin { get; set; } = "AsmFoundation.Sdk";

    /// <summary>
    /// The library names the package's native files derive from (AssemblyNames: calc for calc.dll,
    /// libcalc.so, libcalc.dylib), for the fallback loader. Empty for a package that carries asm
    /// programs only: the targets then move the files and write no loader (a program is started,
    /// never loaded through [DllImport]).
    /// </summary>
    public ITaskItem[] LibraryNames { get; set; } = Array.Empty<ITaskItem>();

    /// <summary>
    /// The packed project's OptionalOnUnlistedRuntimes: true marks every library of the package
    /// optional in the loader, which then never throws its no-fit exception for them (their apps
    /// cope without them: DllNotFoundException, NativeLibrary.TryLoad).
    /// </summary>
    public bool OptionalLibraries { get; set; }

    /// <summary>
    /// Whether the package holds runtimes/ files for the BinariesCopyPath targets to move. False for
    /// a package whose .NET consumers link it instead (WebAssembly archives) and that is here for
    /// its C# bindings only: the move and the loader are then left out.
    /// </summary>
    public bool MovesNativeFiles { get; set; } = true;

    /// <summary>The asm library whose C# bindings the package carries (its import name), or empty for none: the bindings targets are written only with it.</summary>
    public string BindingsLibrary { get; set; } = "";

    /// <summary>The bindings' namespace when the consumer names none (the library's name in PascalCase).</summary>
    public string BindingsNamespace { get; set; } = "";

    /// <summary>The prefix of the baseline's NuGet tokens (see AsmWritePackageBindings.TokenPrefixOf).</summary>
    public string BindingsTokenPrefix { get; set; } = "";

    /// <summary>The API file's path in the package (build/bindings/&lt;library&gt;.api.json): what the generator reads.</summary>
    public string BindingsApiFile { get; set; } = "";

    /// <summary>The bindings generator's path in the package (build/bindings/AsmFoundation.Sdk.Bindings.dll).</summary>
    public string BindingsGenerator { get; set; } = "";

    /// <summary>The generator's version (the SDK's): the shared pick runs the newest among the packages' and the SDK's.</summary>
    public string BindingsGeneratorVersion { get; set; } = "";

    /// <summary>The .targets file to write (written only when its text changes).</summary>
    [Required]
    public string OutputPath { get; set; } = "";

    /// <summary>Writes the targets.</summary>
    /// <returns>True on success; false after logging ASM0061.</returns>
    public override bool Execute()
    {
        try
        {
            // Inside the try: Generate refuses a library name it cannot put in the loader's C#
            // (ArgumentException), which must end as ASM0061, not as an unhandled task failure.
            string text = Generate();
            string? existing = File.Exists(OutputPath) ? File.ReadAllText(OutputPath) : null;
            if (existing != text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(OutputPath))!);
                File.WriteAllText(OutputPath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.LogError(null, "ASM0061", null, OutputPath, 0, 0, 0, 0, "Cannot write the package targets {0}: {1}", OutputPath, ex.Message);
            return false;
        }

        return true;
    }

    /// <summary>The targets text.</summary>
    /// <returns>The MSBuild project, "\n" line ends.</returns>
    /// <exception cref="ArgumentException">A library name holds a quote or a backslash (see <see cref="NativeLoaderSource.Generate"/>).</exception>
    internal string Generate()
    {
        string s = Sanitize(PackageId);
        string id = Xml(PackageId);
        string[] names = LibraryNames.Select(n => n.ItemSpec).Where(n => n.Length != 0).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        // The loader's C# lines, one MSBuild item each. The folder is the consumer's choice, known
        // only in its build: a marker replaced by the property AFTER escaping, so it expands.
        // None for a package of programs only (see LibraryNames).
        const string folderMarker = "@@ASMSDK_FOLDER@@";
        string lines = names.Length == 0 ? "" : string.Join(";",
                NativeLoaderSource.Generate("AsmNativeLibraryLoader_" + s, names.Select(n => (n, folderMarker, OptionalLibraries)), $"{Origin} for the package {PackageId}")
                    .Split('\n').Where(l => l.Length != 0).Select(EscapeLine))
            .Replace(EscapeText(folderMarker), $"$(_AsmPackageFolder_{s})");

        var x = new StringBuilder();
        x.Append("<Project>\n");
        x.Append("  <!--\n");
        if (MovesNativeFiles)
        {
            x.Append($"    Written by {Xml(Origin)} for the package {id} {Xml(PackageVersion)}: where the package's native\n");
            x.Append("    libraries go in the output of a .NET project that references it. Set BinariesCopyPath on the\n");
            x.Append("    PackageReference, or as the project's property: Runtimes (runtimes/{rid}/native), AppFolder,\n");
            x.Append("    RidFolders ({rid}), Auto, or a folder such as native/{rid}. Without it, NuGet's own layout\n");
            x.Append("    stays and nothing here acts. Everything is named for this package only.\n");
        }
        else
        {
            x.Append($"    Written by {Xml(Origin)} for the package {id} {Xml(PackageVersion)}: the C# bindings of its asm\n");
            x.Append("    library (below). Its .NET consumers link it rather than load it, so no file is moved here.\n");
        }

        x.Append("  -->\n\n");
        if (!MovesNativeFiles)
        {
            AppendBindings(x, s, id);
            x.Append("</Project>\n");
            return x.ToString();
        }

        // The value and its folder: properties only, so the loader target can use them before
        // ResolvePackageAssets has run.
        x.Append($"  <Target Name=\"_AsmPackageLayout_{s}\" Condition=\"'$(UsingAsmFoundationSdk)' != 'true'\">\n");
        x.Append("    <ItemGroup>\n");
        x.Append($"      <_AsmPackageReference_{s} Include=\"@(PackageReference)\" Condition=\"'%(Identity)' == '{id}'\" />\n");
        x.Append("    </ItemGroup>\n");
        x.Append("    <PropertyGroup>\n");
        x.Append($"      <_AsmPackageValue_{s}>@(_AsmPackageReference_{s}->'%(BinariesCopyPath)')</_AsmPackageValue_{s}>\n");
        x.Append($"      <_AsmPackageValue_{s} Condition=\"'$(_AsmPackageValue_{s})' == ''\">$(BinariesCopyPath)</_AsmPackageValue_{s}>\n");
        x.Append($"      <_AsmPackageValue_{s}>$(_AsmPackageValue_{s}.Trim())</_AsmPackageValue_{s}>\n");
        x.Append($"      <_AsmPackageActive_{s} Condition=\"'$(_AsmPackageValue_{s})' != '' and '$(_AsmPackageValue_{s})' != 'Auto'\">true</_AsmPackageActive_{s}>\n");
        // Absolute paths, "..", characters no OS takes, a placeholder other than {rid}.
        x.Append($"      <_AsmPackageInvalid_{s} Condition=\"'$(_AsmPackageActive_{s})' == 'true' and $([System.Text.RegularExpressions.Regex]::IsMatch('$(_AsmPackageValue_{s})', '(?i)^[\\\\/]|^[a-z]:|(^|[\\\\/])\\.\\.([\\\\/]|$)|[&lt;&gt;:&quot;|?*]|\\{{(?!rid\\}})|(?&lt;!\\{{rid)\\}}'))\">true</_AsmPackageInvalid_{s}>\n");
        x.Append($"      <_AsmPackageFolder_{s}>$(_AsmPackageValue_{s}.Replace('\\', '/'))</_AsmPackageFolder_{s}>\n");
        x.Append($"      <_AsmPackageFolder_{s} Condition=\"'$(_AsmPackageValue_{s})' == 'Runtimes'\">runtimes/{{rid}}/native</_AsmPackageFolder_{s}>\n");
        x.Append($"      <_AsmPackageFolder_{s} Condition=\"'$(_AsmPackageValue_{s})' == 'RidFolders'\">{{rid}}</_AsmPackageFolder_{s}>\n");
        x.Append($"      <_AsmPackageFolder_{s} Condition=\"'$(_AsmPackageValue_{s})' == 'AppFolder'\"></_AsmPackageFolder_{s}>\n");
        // "./a//b/" means a/b on every OS; {RID} means {rid}.
        x.Append($"      <_AsmPackageFolder_{s}>$([System.Text.RegularExpressions.Regex]::Replace('/$(_AsmPackageFolder_{s})/', '/(\\./)+', '/'))</_AsmPackageFolder_{s}>\n");
        x.Append($"      <_AsmPackageFolder_{s}>$([System.Text.RegularExpressions.Regex]::Replace('$(_AsmPackageFolder_{s})', '/{{2,}}', '/').Trim('/'))</_AsmPackageFolder_{s}>\n");
        x.Append($"      <_AsmPackageFolder_{s}>$([System.Text.RegularExpressions.Regex]::Replace('$(_AsmPackageFolder_{s})', '(?i)\\{{rid\\}}', '{{rid}}'))</_AsmPackageFolder_{s}>\n");
        x.Append($"      <_AsmPackageFolder_{s} Condition=\"'$(_AsmPackageFolder_{s})' == '.'\"></_AsmPackageFolder_{s}>\n");
        x.Append($"      <_AsmPackageDirectory_{s}></_AsmPackageDirectory_{s}>\n");
        x.Append($"      <_AsmPackageDirectory_{s} Condition=\"'$(_AsmPackageFolder_{s})' != ''\">$(_AsmPackageFolder_{s})/</_AsmPackageDirectory_{s}>\n");
        x.Append("    </PropertyGroup>\n");
        x.Append($"    <Error Code=\"ASM0043\" Condition=\"'$(_AsmPackageInvalid_{s})' == 'true'\" Text=\"BinariesCopyPath '$(_AsmPackageValue_{s})' for the package {id} cannot be used. Use Runtimes, AppFolder, RidFolders, Auto, or a folder inside the output: no absolute path, no .., none of &lt; &gt; : &quot; | ? *, and no placeholder but {{rid}}.\" />\n");
        x.Append("  </Target>\n\n");

        // The move: after NuGet resolved the package's assets, before anything copies them.
        x.Append($"  <Target Name=\"_AsmPackageBinariesCopyPath_{s}\" AfterTargets=\"ResolvePackageAssets\" DependsOnTargets=\"_AsmPackageLayout_{s}\" Condition=\"'$(UsingAsmFoundationSdk)' != 'true'\">\n");
        x.Append($"    <ItemGroup Condition=\"'$(_AsmPackageActive_{s})' == 'true' and '$(_AsmPackageInvalid_{s})' != 'true'\">\n");
        // Every metadata reference is qualified: an unqualified %(DestinationSubDirectory) batches
        // over the source list, and NuGet's NativeCopyLocalItems of a RID-specific build define
        // none (MSB4096, measured). So each path is computed from the source item alone.
        string portableDirectory = $"$([System.String]::Copy('$(_AsmPackageDirectory_{s})').Replace('{{rid}}', '%(RuntimeTargetsCopyLocalItems.RuntimeIdentifier)'))";
        string ridDirectory = $"$([System.String]::Copy('$(_AsmPackageDirectory_{s})').Replace('{{rid}}', $([System.Text.RegularExpressions.Regex]::Replace('%(NativeCopyLocalItems.PathInPackage)', '^runtimes/([^/]+)/.*$', '$1'))))";
        x.Append("      <!-- A portable build: every RID's file, with its RID. -->\n");
        x.Append($"      <_AsmPackageMoved_{s} Include=\"@(RuntimeTargetsCopyLocalItems)\" Condition=\"'%(RuntimeTargetsCopyLocalItems.NuGetPackageId)' == '{id}' and '%(RuntimeTargetsCopyLocalItems.AssetType)' == 'native'\">\n");
        x.Append($"        <DestinationSubDirectory>{portableDirectory}</DestinationSubDirectory>\n");
        x.Append($"        <DestinationSubPath>{portableDirectory}%(RuntimeTargetsCopyLocalItems.Filename)%(RuntimeTargetsCopyLocalItems.Extension)</DestinationSubPath>\n");
        x.Append($"      </_AsmPackageMoved_{s}>\n");
        x.Append($"      <RuntimeTargetsCopyLocalItems Remove=\"@(_AsmPackageMoved_{s})\" />\n");
        x.Append($"      <RuntimeTargetsCopyLocalItems Include=\"@(_AsmPackageMoved_{s})\" />\n");
        x.Append("      <!-- A RID-specific build: NuGet's best match, whose RID only its path in the package names. -->\n");
        x.Append($"      <_AsmPackageMovedRid_{s} Include=\"@(NativeCopyLocalItems)\" Condition=\"'%(NativeCopyLocalItems.NuGetPackageId)' == '{id}' and $([System.String]::Copy('%(NativeCopyLocalItems.PathInPackage)').StartsWith('runtimes/'))\">\n");
        x.Append($"        <DestinationSubDirectory>{ridDirectory}</DestinationSubDirectory>\n");
        x.Append($"        <DestinationSubPath>{ridDirectory}%(NativeCopyLocalItems.Filename)%(NativeCopyLocalItems.Extension)</DestinationSubPath>\n");
        x.Append($"      </_AsmPackageMovedRid_{s}>\n");
        x.Append($"      <NativeCopyLocalItems Remove=\"@(_AsmPackageMovedRid_{s})\" />\n");
        x.Append($"      <NativeCopyLocalItems Include=\"@(_AsmPackageMovedRid_{s})\" />\n");
        x.Append($"      <_AsmPackageMovedAll_{s} Include=\"@(_AsmPackageMoved_{s});@(_AsmPackageMovedRid_{s})\" />\n");
        x.Append("    </ItemGroup>\n");
        // A folder without {rid} holds each file name once: two RIDs of one OS would overwrite.
        // Counted into properties first: an item transform's own quotes cannot sit inside a
        // quoted condition string.
        x.Append("    <PropertyGroup>\n");
        x.Append($"      <_AsmPackageMovedCount_{s}>@(_AsmPackageMovedAll_{s}->Count())</_AsmPackageMovedCount_{s}>\n");
        x.Append($"      <_AsmPackageDistinctCount_{s}>@(_AsmPackageMovedAll_{s}->'%(DestinationSubPath)'->Distinct()->Count())</_AsmPackageDistinctCount_{s}>\n");
        x.Append("    </PropertyGroup>\n");
        x.Append($"    <Error Code=\"ASM0044\" Condition=\"'$(_AsmPackageMovedCount_{s})' != '$(_AsmPackageDistinctCount_{s})'\" Text=\"BinariesCopyPath '$(_AsmPackageValue_{s})' puts two files of the package {id} on one path: @(_AsmPackageMovedAll_{s}->'%(DestinationSubPath)', ', '). Add {{rid}} to the folder (for example native/{{rid}}).\" />\n");
        x.Append("  </Target>\n\n");
        AppendDepsLocalPaths(x, s);
        AppendEmbedding(x, s, id);

        // The fallback loader, for what reads no deps.json (NativeAOT). Before BeforeCompile:
        // _GenerateCompileDependencyCache hashes @(Compile) right after it, and only that hash
        // makes CoreCompile run again when the loader leaves the list (a layout back to Auto).
        // A package of programs only has no library to load, and gets no loader target.
        if (names.Length != 0)
        {
            x.Append($"  <Target Name=\"_AsmPackageNativeLoader_{s}\" BeforeTargets=\"BeforeCompile\" DependsOnTargets=\"_AsmPackageLayout_{s}\"\n");
            x.Append("          Condition=\"'$(UsingAsmFoundationSdk)' != 'true' and '$(Language)' == 'C#' and '$(AsmGenerateNativeLibraryLoader)' != 'false' and '$(TargetFrameworkIdentifier)' == '.NETCoreApp' and $([MSBuild]::VersionGreaterThanOrEquals('$(TargetFrameworkVersion.TrimStart(`vV`))', '5.0'))\">\n");
            x.Append("    <PropertyGroup>\n");
            x.Append($"      <_AsmPackageLoaderPath_{s}>$(IntermediateOutputPath)AsmNativeLibraryLoader.{s}.g.cs</_AsmPackageLoaderPath_{s}>\n");
            x.Append("    </PropertyGroup>\n");
            x.Append($"    <WriteLinesToFile Condition=\"'$(_AsmPackageActive_{s})' == 'true' and '$(_AsmPackageInvalid_{s})' != 'true' and '$(_AsmPackageFolder_{s})' != ''\"\n");
            x.Append($"                      File=\"$(_AsmPackageLoaderPath_{s})\" Overwrite=\"true\" WriteOnlyWhenDifferent=\"true\"\n");
            x.Append($"                      Lines=\"{lines}\" />\n");
            x.Append($"    <ItemGroup Condition=\"'$(_AsmPackageActive_{s})' == 'true' and '$(_AsmPackageInvalid_{s})' != 'true' and '$(_AsmPackageFolder_{s})' != ''\">\n");
            x.Append($"      <Compile Include=\"$(_AsmPackageLoaderPath_{s})\" />\n");
            x.Append($"      <FileWrites Include=\"$(_AsmPackageLoaderPath_{s})\" />\n");
            x.Append("    </ItemGroup>\n");
            x.Append("  </Target>\n");
        }

        AppendBindings(x, s, id);
        x.Append("</Project>\n");
        return x.ToString();
    }

    /// <summary>
    /// The C# of the inline task that writes "localPath" into deps.json for this package's moved
    /// native files (see <see cref="AppendDepsLocalPaths"/>): the body of its Execute, for
    /// RoslynCodeTaskFactory (Type="Fragment"; the factory appends the return of
    /// !Log.HasLoggedErrors).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Text, not a JSON library: RoslynCodeTaskFactory compiles against .NET Standard's reference
    /// assemblies, where System.Text.Json is not, on every MSBuild (the .NET SDK's and Visual
    /// Studio's on .NET Framework). The edit is safe as text because deps.json is the .NET SDK's
    /// own indented output, and an asset's object (rid, assetType, fileVersion, assemblyVersion)
    /// holds strings only: its closing brace is the first one after its opening brace. The key is
    /// the file's path in the package (PathInPackage), unique to this package's file.
    /// </para>
    /// <para>
    /// Idempotent: an object that already has "localPath" (an earlier run on a deps file the SDK
    /// left up to date, or an SDK that writes it) is left as it is, and the file is written only
    /// when something changed. No $( @( or %( sequence may appear here: MSBuild hands the Task
    /// body to the factory as written, and the rule keeps a later edit from depending on that.
    /// </para>
    /// </remarks>
    private const string DepsLocalPathsCode = """
        // Adds "localPath" to the deps.json entries of this package's moved native files: the .NET 10
        // SDKs write each entry under the file's path in the package and leave out where
        // BinariesCopyPath put it, so the host looked for the file at the key (a portable app) or
        // beside the app (a RID-specific one). The .NET 11 SDK writes the same localPath itself.
        string text = System.IO.File.ReadAllText(DepsFile);
        string edited = text;
        foreach (Microsoft.Build.Framework.ITaskItem asset in Assets)
        {
            string key = asset.GetMetadata("PathInPackage").Replace('\\', '/');
            string local = asset.GetMetadata("DestinationSubPath").Replace('\\', '/');
            if (key.Length == 0 || local.Length == 0)
            {
                continue;
            }

            // JSON string escaping of the value (a folder name may hold a quote or a backslash).
            string value = local.Replace("\\", "\\\\").Replace("\"", "\\\"");
            // Group 1: the key and its opening brace; 2: the whitespace before the first property,
            // reused so the new line is indented as its neighbours; 3: the rest of the object.
            edited = System.Text.RegularExpressions.Regex.Replace(
                edited,
                "(\"" + System.Text.RegularExpressions.Regex.Escape(key) + "\"\\s*:\\s*\\{)(\\s*)([^}]*\\})",
                match => match.Groups[3].Value.Contains("\"localPath\"")
                    ? match.Value
                    : match.Groups[1].Value + match.Groups[2].Value + "\"localPath\": \"" + value + "\"," + match.Groups[2].Value + match.Groups[3].Value);
        }

        if (edited != text)
        {
            System.IO.File.WriteAllText(DepsFile, edited);
            Log.LogMessage(Microsoft.Build.Framework.MessageImportance.Low, "localPath written for moved native files in " + DepsFile);
        }
        """;

    /// <summary>
    /// Appends the targets that give this package's moved native files their "localPath" in
    /// deps.json on the .NET 10 SDKs, and the inline task they run.
    /// </summary>
    /// <param name="x">Where to write.</param>
    /// <param name="s">The package id as part of an MSBuild name.</param>
    /// <remarks>
    /// <para>
    /// Why: the move (above) sets DestinationSubPath on NuGet's items, and the .NET 11 SDK's
    /// GenerateDepsFile turns that into each entry's localPath, which the host loads from. The
    /// .NET 10 SDKs never write localPath (measured 2026-12-04: the same project and packages,
    /// rebuilt with SDKs 10.0.101 and 10.0.404, got none; 11.0.100 wrote native/&lt;rid&gt;/...;
    /// SDK 10.0.404's Microsoft.NET.Build.Tasks.dll holds no "localPath" at all). The files
    /// still moved, so on .NET 10 an app without the generated loader (F#, Visual Basic) failed
    /// with DllNotFoundException, portable or RID-specific (CI run 46701351085, the x64
    /// machines; the owner's choice of 2026-12-04, "Fix it in 0.5.0"). A C# app loaded through
    /// the loader, which hid it.
    /// </para>
    /// <para>
    /// Where: the two files the .NET SDK writes, as AsmFoundation.Sdk edits them for project
    /// references (_AsmAddNativeAssetsToBuildDepsFile, _AsmAddNativeAssetsToPublishDepsFile):
    /// after GenerateBuildDependencyFile, the build's ProjectDepsFilePath; after
    /// GeneratePublishDependencyFile, IntermediateDepsFilePath, which publish copies or a
    /// single-file publish bundles.
    /// </para>
    /// <para>
    /// Footguns: an inline task, because the package's consumers have no task assembly of
    /// AsmFoundation.Sdk's (see the class remarks); RoslynCodeTaskFactory compiles it on first
    /// use in a build, so the targets run only where needed: a .NET SDK below 11 and files this
    /// package moved. Each package names its task after itself, so packages packed by
    /// different SDK versions never share one.
    /// </para>
    /// </remarks>
    private static void AppendDepsLocalPaths(StringBuilder x, string s)
    {
        string when = $"'$(UsingAsmFoundationSdk)' != 'true' and '@(_AsmPackageMovedAll_{s})' != '' and '$(GenerateDependencyFile)' == 'true' and '$(NETCoreSdkVersion)' != '' and $([MSBuild]::VersionLessThan('$(NETCoreSdkVersion)', '11.0'))";
        x.Append("  <!-- deps.json's localPath for the moved files, which the .NET 10 SDKs leave out (the .NET 11 SDK\n");
        x.Append("       writes it): without it the host looked for each file where NuGet would have put it. -->\n");
        x.Append($"  <UsingTask TaskName=\"_AsmPackageDepsLocalPaths_{s}\" TaskFactory=\"RoslynCodeTaskFactory\" AssemblyFile=\"$(MSBuildToolsPath)\\Microsoft.Build.Tasks.Core.dll\" Condition=\"'$(UsingAsmFoundationSdk)' != 'true'\">\n");
        x.Append("    <ParameterGroup>\n");
        x.Append("      <DepsFile ParameterType=\"System.String\" Required=\"true\" />\n");
        x.Append("      <Assets ParameterType=\"Microsoft.Build.Framework.ITaskItem[]\" Required=\"true\" />\n");
        x.Append("    </ParameterGroup>\n");
        x.Append("    <Task>\n");
        x.Append("      <Code Type=\"Fragment\" Language=\"cs\"><![CDATA[\n");
        foreach (string line in DepsLocalPathsCode.Split('\n'))
        {
            x.Append(line.Length == 0 ? "\n" : "        " + line.TrimEnd('\r') + "\n");
        }

        x.Append("      ]]></Code>\n");
        x.Append("    </Task>\n");
        x.Append("  </UsingTask>\n");
        x.Append($"  <Target Name=\"_AsmPackageBuildDepsLocalPaths_{s}\" AfterTargets=\"GenerateBuildDependencyFile\" Condition=\"{when} and Exists('$(ProjectDepsFilePath)')\">\n");
        x.Append($"    <_AsmPackageDepsLocalPaths_{s} DepsFile=\"$(ProjectDepsFilePath)\" Assets=\"@(_AsmPackageMovedAll_{s})\" />\n");
        x.Append("  </Target>\n");
        x.Append($"  <Target Name=\"_AsmPackagePublishDepsLocalPaths_{s}\" AfterTargets=\"GeneratePublishDependencyFile\" Condition=\"{when} and '$(IntermediateDepsFilePath)' != '' and Exists('$(IntermediateDepsFilePath)')\">\n");
        x.Append($"    <_AsmPackageDepsLocalPaths_{s} DepsFile=\"$(IntermediateDepsFilePath)\" Assets=\"@(_AsmPackageMovedAll_{s})\" />\n");
        x.Append("  </Target>\n\n");
    }

    /// <summary>
    /// Appends the targets that put this package's native files into the package of a .NET library
    /// that takes it with <c>PrivateAssets="all"</c>, as AsmFoundation.Sdk puts a private asm
    /// ProjectReference's libraries in (_AsmEmbedNativeAssetsInPackage). Without them such a
    /// library's package held no native file and no dependency, and every user of it failed with
    /// DllNotFoundException at the first call (OpenBugs OB-3, found 2026-11-28).
    /// </summary>
    /// <param name="x">Where to write.</param>
    /// <param name="s">The package id as part of an MSBuild name.</param>
    /// <param name="id">The package id, XML-escaped.</param>
    /// <remarks>
    /// <para>
    /// Here, not in the SDK: a library that only takes asm packages never imports
    /// AsmFoundation.Sdk's consumer targets (they come with an .asmproj reference), so the
    /// package's own targets are the only code that runs in its pack. NuGet resolved the files
    /// already, for the library's own build (RuntimeTargetsCopyLocalItems, or the RID's
    /// NativeCopyLocalItems), with the path each has in this package (PathInPackage), which the
    /// library's package keeps: runtimes/&lt;rid&gt;/native/, where NuGet gives each of its users its
    /// RID's file. The folder is the PackagePath, not the file: NuGet reads a PackagePath without
    /// the source's extension as a folder, so an extensionless program would land in a folder of
    /// its own name (measured by the SDK's own embedding).
    /// </para>
    /// <para>
    /// What does not follow: the library's package gets no targets of ours (no task assembly runs
    /// in its pack to write them), so its users have NuGet's layout, and BinariesCopyPath on their
    /// reference to the library does not move the files (the private ProjectReference's embedding
    /// writes such targets; see OB-5 for the layout question).
    /// </para>
    /// <para>
    /// Footgun, measured 2026-11-28: a library for several target frameworks packs each
    /// framework's content in that framework's build, and the same files from two of them stop
    /// the pack with NU5118 under TreatWarningsAsErrors. So only the first framework, in
    /// TargetFrameworks' order, whose reference is private packs them: each framework's build asks
    /// the frameworks BEFORE it in the list (_AsmPackageEmbedsHere_*, a call MSBuild answers from
    /// the builds pack already made), and packs only when none of them is private. Asking only
    /// earlier ones keeps the calls acyclic: pack builds the frameworks in parallel, and two that
    /// asked each other could each wait on the other. A framework that does not reference the
    /// package at all has no such target (NuGet imports these targets per framework):
    /// SkipNonexistentTargets. A TargetFramework the list does not hold (a pack of one framework
    /// by -p:TargetFramework) asks no one.
    /// </para>
    /// </remarks>
    private static void AppendEmbedding(StringBuilder x, string s, string id)
    {
        x.Append("  <!--\n");
        x.Append("    dotnet pack of a .NET library that takes this package with PrivateAssets=\"all\": the\n");
        x.Append("    package's native files go into the library's package, at the paths they have here\n");
        x.Append("    (runtimes/<rid>/native/), as AsmFoundation.Sdk does with a private asm ProjectReference. A\n");
        x.Append("    private reference flows to nobody, so without them every user of the library would get no\n");
        x.Append("    native file. Only the first target framework (TargetFrameworks' order) whose reference is\n");
        x.Append("    private packs them: the same file from two frameworks is NU5118.\n");
        x.Append("  -->\n");
        x.Append("  <PropertyGroup Condition=\"'$(UsingAsmFoundationSdk)' != 'true'\">\n");
        x.Append($"    <TargetsForTfmSpecificContentInPackage>$(TargetsForTfmSpecificContentInPackage);_AsmPackageEmbed_{s}</TargetsForTfmSpecificContentInPackage>\n");
        x.Append("  </PropertyGroup>\n");
        // Whether this framework's reference is private: its TargetFramework when it is, nothing
        // otherwise. Asked by the later frameworks' _AsmPackageEmbed_* (see the remarks).
        x.Append($"  <Target Name=\"_AsmPackageEmbedsHere_{s}\" Returns=\"@(_AsmPackageEmbedHere_{s})\" Condition=\"'$(UsingAsmFoundationSdk)' != 'true'\">\n");
        x.Append("    <ItemGroup>\n");
        x.Append($"      <_AsmPackageEmbedReference_{s} Include=\"@(PackageReference)\" Condition=\"'%(Identity)' == '{id}' and $([System.Text.RegularExpressions.Regex]::IsMatch('%(PackageReference.PrivateAssets)', '(?i)(^|;)\\s*all\\s*(;|$)'))\" />\n");
        x.Append($"      <_AsmPackageEmbedHere_{s} Include=\"$(TargetFramework)\" Condition=\"'@(_AsmPackageEmbedReference_{s})' != ''\" />\n");
        x.Append("    </ItemGroup>\n");
        x.Append("  </Target>\n");
        x.Append($"  <Target Name=\"_AsmPackageEmbed_{s}\" DependsOnTargets=\"ResolvePackageAssets;_AsmPackageEmbedsHere_{s}\" Condition=\"'$(UsingAsmFoundationSdk)' != 'true'\">\n");
        // The frameworks before this one in TargetFrameworks: the list up to this framework's
        // entry (escaped: "net8.0" is a pattern with a dot). Not found (a pack of one framework
        // by -p:TargetFramework), or a single-framework project: none. Unescaped: MSBuild escapes
        // a property function's result, so its ";" would stay "%3b", and the Include below would
        // make ONE item ";net8.0;", asking a framework NuGet imports nothing for (measured
        // 2026-11-28: the target "does not exist" there, and both frameworks packed: NU5118).
        x.Append($"    <PropertyGroup Condition=\"'@(_AsmPackageEmbedHere_{s})' != '' and '$(TargetFrameworks)' != ''\">\n");
        x.Append($"      <_AsmPackageEmbedList_{s}>;$(TargetFrameworks);</_AsmPackageEmbedList_{s}>\n");
        x.Append($"      <_AsmPackageEmbedPattern_{s}>$([System.Text.RegularExpressions.Regex]::Escape('$(TargetFramework)'))</_AsmPackageEmbedPattern_{s}>\n");
        x.Append($"      <_AsmPackageEmbedEarlier_{s}>$([MSBuild]::Unescape($([System.Text.RegularExpressions.Regex]::Replace('$(_AsmPackageEmbedList_{s})', '(?is);\\s*$(_AsmPackageEmbedPattern_{s})\\s*;.*$', ';'))))</_AsmPackageEmbedEarlier_{s}>\n");
        x.Append($"      <_AsmPackageEmbedEarlier_{s} Condition=\"'$(_AsmPackageEmbedEarlier_{s})' == '$(_AsmPackageEmbedList_{s})'\"></_AsmPackageEmbedEarlier_{s}>\n");
        x.Append("    </PropertyGroup>\n");
        x.Append($"    <ItemGroup Condition=\"'$(_AsmPackageEmbedEarlier_{s})' != ''\">\n");
        x.Append($"      <_AsmPackageEmbedFramework_{s} Include=\"$(_AsmPackageEmbedEarlier_{s})\" />\n");
        x.Append("    </ItemGroup>\n");
        x.Append($"    <MSBuild Condition=\"'@(_AsmPackageEmbedFramework_{s})' != ''\" Projects=\"$(MSBuildProjectFullPath)\" Targets=\"_AsmPackageEmbedsHere_{s}\"\n");
        x.Append($"             Properties=\"TargetFramework=%(_AsmPackageEmbedFramework_{s}.Identity)\" SkipNonexistentTargets=\"true\">\n");
        x.Append($"      <Output TaskParameter=\"TargetOutputs\" ItemName=\"_AsmPackageEmbedEarlierPrivate_{s}\" />\n");
        x.Append("    </MSBuild>\n");
        x.Append("    <PropertyGroup>\n");
        x.Append($"      <_AsmPackageEmbedNow_{s} Condition=\"'@(_AsmPackageEmbedHere_{s})' != '' and '@(_AsmPackageEmbedEarlierPrivate_{s})' == ''\">true</_AsmPackageEmbedNow_{s}>\n");
        x.Append("    </PropertyGroup>\n");
        // Every metadata reference is qualified, as in the move above: NativeCopyLocalItems of a
        // RID-specific build define no AssetType (MSB4096 otherwise).
        x.Append($"    <ItemGroup Condition=\"'$(_AsmPackageEmbedNow_{s})' == 'true'\">\n");
        x.Append($"      <_AsmPackageEmbedded_{s} Include=\"@(RuntimeTargetsCopyLocalItems)\" Condition=\"'%(RuntimeTargetsCopyLocalItems.NuGetPackageId)' == '{id}' and '%(RuntimeTargetsCopyLocalItems.AssetType)' == 'native'\" />\n");
        x.Append($"      <_AsmPackageEmbedded_{s} Include=\"@(NativeCopyLocalItems)\" Condition=\"'%(NativeCopyLocalItems.NuGetPackageId)' == '{id}' and $([System.String]::Copy('%(NativeCopyLocalItems.PathInPackage)').StartsWith('runtimes/'))\" />\n");
        x.Append($"      <TfmSpecificPackageFile Include=\"@(_AsmPackageEmbedded_{s})\" PackagePath=\"$([System.Text.RegularExpressions.Regex]::Replace('%(_AsmPackageEmbedded_{s}.PathInPackage)', '[^/]*$', ''))\" />\n");
        x.Append($"      <_AsmPackageEmbedded_{s} Remove=\"@(_AsmPackageEmbedded_{s})\" />\n");
        x.Append("    </ItemGroup>\n");
        x.Append("  </Target>\n\n");
    }

    /// <summary>
    /// The settings of a package's bindings, in the order the SDK's shape rules read them
    /// (Shapes.Resolve), each with its AsmBindings item metadata, its project property, its
    /// default and its values (null for true/false).
    /// </summary>
    private static readonly (string Name, string Property, string Default, string[]? Values)[] BindingsSettings =
    {
        ("Nesting", "AsmBindingsNesting", "Files", ShapeSettings.NestingNames),
        ("SpanOverloads", "AsmBindingsSpanOverloads", "true", null),
        ("Visibility", "AsmBindingsVisibility", "Internal", ShapeSettings.VisibilityNames),
        ("ClassKind", "AsmBindingsClassKind", "Static", ShapeSettings.ClassKindNames),
        ("Virtual", "AsmBindingsVirtual", "false", null),
        ("Sealed", "AsmBindingsSealed", "false", null),
        ("DefaultBindings", "AsmDefaultBindings", "true", null),
    };

    /// <summary>
    /// Appends the targets of the package's C# bindings, when it has them (<see cref="BindingsLibrary"/>):
    /// the tokens of its baseline, computed and checked from the consumer's settings; the switch
    /// to the generator; and the shared targets.
    /// </summary>
    /// <param name="x">Where to write.</param>
    /// <param name="s">The package id as part of an MSBuild name.</param>
    /// <param name="id">The package id, XML-escaped.</param>
    /// <remarks>
    /// <para>
    /// Every check and every message is the SDK's (the same shape rules, Shapes, compiled into this
    /// task: each combination's message is taken from them, not retyped), but run by MSBuild alone:
    /// the package does not depend on AsmFoundation.Sdk. The precedence is the SDK's too, as far as
    /// a written baseline goes (an attribute turns the generator on, which reads the rest): the
    /// project's &lt;AsmBindings Include="library" /&gt; item, then the AsmBindings* property, then
    /// the default. The first error stops the build, so two packages never repeat one message.
    /// </para>
    /// <para>
    /// The timing: NuGet preprocesses the content files in RunProduceContentAssets, which the .NET
    /// SDK runs before AssignProjectConfiguration, long before ResolveProjectReferences; the tokens
    /// are filled just before it, and the switch looked at just after it, when the baseline is a
    /// Compile item that can be taken out again.
    /// </para>
    /// </remarks>
    private void AppendBindings(StringBuilder x, string s, string id)
    {
        if (BindingsLibrary.Length == 0)
        {
            return;
        }

        string library = Xml(BindingsLibrary);
        string p = BindingsTokenPrefix;
        // The bindings live where a .NET consumer can see them: C#, .NET 7 or later (the
        // contentFiles folder is net7.0, which NuGet gives no older framework, so the gate only
        // spares the others the work). Never in an asm project, which imports these targets too.
        const string gate = "'$(UsingAsmFoundationSdk)' != 'true' and '$(Language)' == 'C#'";
        // The tokens serve the F# baseline too (contentFiles/fs, dotnet-integration plan, phase 9):
        // the same settings, checks and namespace; F# reads its layout from symbols instead.
        const string tokensGate = "'$(UsingAsmFoundationSdk)' != 'true' and ('$(Language)' == 'C#' or '$(Language)' == 'F#')";
        const string fsharpGate = "'$(UsingAsmFoundationSdk)' != 'true' and '$(Language)' == 'F#'";
        const string active = "'$(AsmGenerateBindings)' != 'false' and '$(TargetFrameworkIdentifier)' == '.NETCoreApp' and $([MSBuild]::VersionGreaterThanOrEquals('$(TargetFrameworkVersion.TrimStart(`vV`))', '7.0'))";

        x.Append("\n  <!--\n");
        x.Append($"    The C# bindings of the asm library {library}: its baseline, contentFiles/cs/net7.0/AsmBindings/{library}.cs.pp,\n");
        x.Append("    which NuGet compiles into every C# project for .NET 7 or later that references this package,\n");
        x.Append($"    its $tokens$ filled from the project's settings by _AsmPackageBindingsTokens_{s}: an\n");
        x.Append($"    <AsmBindings Include=\"{library}\" /> item (Namespace, Nesting, SpanOverloads, Visibility, ClassKind,\n");
        x.Append("    Virtual, Sealed, DefaultBindings), else the properties AsmBindingsNesting, AsmBindingsSpanOverloads,\n");
        x.Append("    AsmBindingsVisibility, AsmBindingsClassKind, AsmBindingsVirtual, AsmBindingsSealed and\n");
        x.Append("    AsmDefaultBindings. When the project's code names the bindings attribute, the newest bindings\n");
        x.Append("    generator among the packages' and AsmFoundation.Sdk's takes over, reading the API file\n");
        x.Append($"    (build/bindings/{library}.api.json), and the written baseline steps aside (_AsmPackageBindings_{s}).\n");
        x.Append("    AsmGenerateBindings=false removes the bindings.\n");
        x.Append("  -->\n");
        // Visible to the generator: the item's settings travel on the API file, the properties as
        // they are. Duplicate metadata entries are harmless (the editorconfig step batches them by
        // name); duplicate properties are excluded, the SDK's own included.
        x.Append($"  <ItemGroup Condition=\"{gate}\">\n");
        x.Append("    <CompilerVisibleItemMetadata Include=\"AdditionalFiles\" MetadataName=\"AsmApiFile\" />\n");
        foreach (string name in ShapeSettings.ItemMetadataNames)
        {
            x.Append($"    <CompilerVisibleItemMetadata Include=\"AdditionalFiles\" MetadataName=\"AsmBindings{name}\" />\n");
        }

        // Below .NET 7: the marks of an API file whose bindings the project does not get (ASM0151).
        x.Append($"    <CompilerVisibleItemMetadata Include=\"AdditionalFiles\" MetadataName=\"{ShapeSettings.UnavailableMetadata}\" />\n");
        x.Append($"    <CompilerVisibleItemMetadata Include=\"AdditionalFiles\" MetadataName=\"{ShapeSettings.OriginMetadata}\" />\n");

        foreach ((string _, string property, string _, string[]? _) in BindingsSettings)
        {
            x.Append($"    <CompilerVisibleProperty Include=\"{property}\" Exclude=\"@(CompilerVisibleProperty)\" />\n");
        }

        x.Append("  </ItemGroup>\n\n");

        // The tokens: every setting resolved (item, property, default), checked, then handed to
        // NuGet as PreprocessorValue items. Filled even when the bindings are off or a value is
        // wrong (with the defaults), so the content file always preprocesses.
        x.Append($"  <Target Name=\"_AsmPackageBindingsTokens_{s}\" BeforeTargets=\"RunProduceContentAssets\" Condition=\"{tokensGate}\">\n");
        x.Append("    <ItemGroup>\n");
        x.Append($"      <_AsmBindingsItem_{s} Include=\"@(AsmBindings)\" Condition=\"'%(Identity)' == '{library}'\" />\n");
        x.Append("    </ItemGroup>\n");
        x.Append("    <PropertyGroup>\n");
        x.Append($"      <_AsmBindingsActive_{s} Condition=\"{active}\">true</_AsmBindingsActive_{s}>\n");
        x.Append($"      <_AsmBindingsNamespace_{s}>@(_AsmBindingsItem_{s}->'%(Namespace)')</_AsmBindingsNamespace_{s}>\n");
        x.Append($"      <_AsmBindingsNamespace_{s}>$(_AsmBindingsNamespace_{s}.Trim())</_AsmBindingsNamespace_{s}>\n");
        x.Append($"      <_AsmBindingsNamespace_{s} Condition=\"'$(_AsmBindingsNamespace_{s})' == ''\">{Xml(BindingsNamespace)}</_AsmBindingsNamespace_{s}>\n");
        foreach ((string name, string property, string _, string[]? values) in BindingsSettings)
        {
            string text = $"_AsmBindings{name}Text_{s}";
            string value = $"_AsmBindings{name}_{s}";
            string itemProblem = $"_AsmBindings{name}ItemProblem_{s}";
            string propertyText = $"_AsmBindings{name}PropertyText_{s}";
            string propertyProblem = $"_AsmBindings{name}PropertyProblem_{s}";
            // The item's value first; a value that is no option's is the item's problem, and
            // then, as in the SDK, the property is read as if the item said nothing.
            x.Append($"      <{text}>@(_AsmBindingsItem_{s}->'%({name})')</{text}>\n");
            x.Append($"      <{text}>$({text}.Trim())</{text}>\n");
            x.Append($"      <{value}></{value}>\n");
            AppendCanonical(x, value, text, values, onlyIfEmpty: false);
            string itemMessage = values is null
                ? $"The AsmBindings item of {BindingsLibrary}: {name} is '$({text})', which is not true or false"
                : $"The AsmBindings item of {BindingsLibrary}: {name} is '$({text})', which is not one of {string.Join(", ", values)}";
            x.Append($"      <{itemProblem} Condition=\"'$({text})' != '' and '$({value})' == ''\">{EscapeMessage(itemMessage)}</{itemProblem}>\n");
            x.Append($"      <{propertyText} Condition=\"'$({value})' == ''\">$({property}.Trim())</{propertyText}>\n");
            AppendCanonical(x, value, propertyText, values, onlyIfEmpty: true);
            string propertyMessage = values is null
                ? $"{property} is '$({propertyText})', which is not true or false"
                : $"{property} is '$({propertyText})', which is not one of {string.Join(", ", values)}";
            x.Append($"      <{propertyProblem} Condition=\"'$({propertyText})' != '' and '$({value})' == ''\">{EscapeMessage(propertyMessage)}</{propertyProblem}>\n");
        }

        x.Append("    </PropertyGroup>\n");
        foreach ((string name, string _, string _, string[]? _) in BindingsSettings)
        {
            x.Append($"    <Error Code=\"ASM0146\" Condition=\"'$(_AsmBindingsActive_{s})' == 'true' and '$(_AsmBindings{name}ItemProblem_{s})' != ''\" Text=\"$(_AsmBindings{name}ItemProblem_{s})\" />\n");
            x.Append($"    <Error Code=\"ASM0146\" Condition=\"'$(_AsmBindingsActive_{s})' == 'true' and '$(_AsmBindings{name}PropertyProblem_{s})' != ''\" Text=\"$(_AsmBindings{name}PropertyProblem_{s})\" />\n");
        }

        // The defaults, before the combinations are judged (as the SDK's rules resolve every
        // option first: Virtual on an unset ClassKind is Virtual on Static). A wrong value reached
        // only an inactive project (no error above), whose baseline is never compiled; the
        // default keeps its tokens well-formed anyway.
        x.Append("    <PropertyGroup>\n");
        foreach ((string name, string _, string defaultValue, string[]? _) in BindingsSettings)
        {
            x.Append($"      <_AsmBindings{name}_{s} Condition=\"'$(_AsmBindings{name}_{s})' == ''\">{defaultValue}</_AsmBindings{name}_{s}>\n");
        }

        x.Append("    </PropertyGroup>\n");

        // What C# cannot do with a shape: the SDK's own messages, one per combination.
        string what = BindingsLibrary + "'s baseline";
        var combinations = new (string Condition, string Message)[]
        {
            ($"'$(_AsmBindingsClassKind_{s})' == 'Static' and '$(_AsmBindingsVisibility_{s})' == 'ProtectedInternal'", Shapes.Problems(what, instance: false, visibility: 2, isVirtual: false, isSealed: false).Single()),
            ($"'$(_AsmBindingsClassKind_{s})' == 'Static' and '$(_AsmBindingsVirtual_{s})' == 'true'", Shapes.Problems(what, instance: false, visibility: 0, isVirtual: true, isSealed: false).Single()),
            ($"'$(_AsmBindingsClassKind_{s})' == 'Static' and '$(_AsmBindingsSealed_{s})' == 'true'", Shapes.Problems(what, instance: false, visibility: 0, isVirtual: false, isSealed: true).Single()),
            ($"'$(_AsmBindingsVirtual_{s})' == 'true' and '$(_AsmBindingsSealed_{s})' == 'true'", Shapes.Problems(what, instance: true, visibility: 0, isVirtual: true, isSealed: true).Single()),
        };
        foreach ((string condition, string message) in combinations)
        {
            x.Append($"    <Error Code=\"ASM0146\" Condition=\"'$(_AsmBindingsActive_{s})' == 'true' and {condition}\" Text=\"{EscapeMessage(message)}\" />\n");
        }

        // The namespace: dotted C# identifiers, as the SDK checks it (letters or _, then letters,
        // digits or _). The message keeps the SDK's words; the namespace is inserted by MSBuild.
        x.Append($"    <Error Code=\"ASM0146\" Condition=\"'$(_AsmBindingsActive_{s})' == 'true' and !$([System.Text.RegularExpressions.Regex]::IsMatch('$(_AsmBindingsNamespace_{s})', '^[\\p{{L}}_][\\p{{L}}\\p{{Nd}}_]*(\\.[\\p{{L}}_][\\p{{L}}\\p{{Nd}}_]*)*$'))\"\n");
        x.Append($"           Text=\"{EscapeMessage(BindingsLibrary + "'s baseline namespace '")}$(_AsmBindingsNamespace_{s}){EscapeMessage("' is not a C# namespace name")}\" />\n");

        // The values the tokens take, from the resolved settings.
        x.Append("    <PropertyGroup>\n");
        x.Append($"      <_AsmBindingsAccess_{s}>internal</_AsmBindingsAccess_{s}>\n");
        x.Append($"      <_AsmBindingsAccess_{s} Condition=\"'$(_AsmBindingsVisibility_{s})' == 'Public'\">public</_AsmBindingsAccess_{s}>\n");
        x.Append($"      <_AsmBindingsAccess_{s} Condition=\"'$(_AsmBindingsVisibility_{s})' == 'ProtectedInternal'\">protected internal</_AsmBindingsAccess_{s}>\n");
        // Namespace-level types are public or internal: a protected internal member's class is public.
        x.Append($"      <_AsmBindingsTypeAccess_{s}>public</_AsmBindingsTypeAccess_{s}>\n");
        x.Append($"      <_AsmBindingsTypeAccess_{s} Condition=\"'$(_AsmBindingsVisibility_{s})' == 'Internal'\">internal</_AsmBindingsTypeAccess_{s}>\n");
        x.Append($"      <_AsmBindingsMembers_{s}>$(_AsmBindingsAccess_{s})</_AsmBindingsMembers_{s}>\n");
        x.Append($"      <_AsmBindingsMembers_{s} Condition=\"'$(_AsmBindingsVirtual_{s})' == 'true'\">$(_AsmBindingsAccess_{s}) virtual</_AsmBindingsMembers_{s}>\n");
        x.Append($"      <_AsmBindingsClassModifiers_{s}>$(_AsmBindingsTypeAccess_{s})</_AsmBindingsClassModifiers_{s}>\n");
        x.Append($"      <_AsmBindingsClassModifiers_{s} Condition=\"'$(_AsmBindingsSealed_{s})' == 'true'\">$(_AsmBindingsTypeAccess_{s}) sealed</_AsmBindingsClassModifiers_{s}>\n");
        x.Append("    </PropertyGroup>\n");
        x.Append("    <ItemGroup>\n");
        var tokens = new (string Suffix, string Value)[]
        {
            ("namespace", $"$(_AsmBindingsNamespace_{s})"),
            ("nesting", $"$(_AsmBindingsNesting_{s})"),
            ("classkind", $"$(_AsmBindingsClassKind_{s})"),
            ("spanoverloads", $"$(_AsmBindingsSpanOverloads_{s})"),
            ("functions", $"$(_AsmBindingsDefaultBindings_{s})"),
            ("access", $"$(_AsmBindingsAccess_{s})"),
            ("typeaccess", $"$(_AsmBindingsTypeAccess_{s})"),
            ("members", $"$(_AsmBindingsMembers_{s})"),
            ("classmodifiers", $"$(_AsmBindingsClassModifiers_{s})"),
        };
        foreach ((string suffix, string value) in tokens)
        {
            x.Append($"      <PreprocessorValue Include=\"{p}{suffix}\" Value=\"{value}\" />\n");
        }

        x.Append("    </ItemGroup>\n");
        // F#: no #define, so the layout's symbols join the project's DefineConstants, named for
        // this package (FSharpEmitter.Symbol); and the two settings F# cannot follow are said.
        string symbols = string.Join(";",
            FSharpEmitter.Symbol(p, "NESTING", $"$(_AsmBindingsNesting_{s})"),
            FSharpEmitter.Symbol(p, "KIND", $"$(_AsmBindingsClassKind_{s})"),
            FSharpEmitter.Symbol(p, "FUNCTIONS", $"$(_AsmBindingsDefaultBindings_{s})"),
            FSharpEmitter.Symbol(p, "VIRTUAL", $"$(_AsmBindingsVirtual_{s})"),
            FSharpEmitter.Symbol(p, "SEALED", $"$(_AsmBindingsSealed_{s})"));
        x.Append("    <PropertyGroup Condition=\"'$(Language)' == 'F#'\">\n");
        x.Append($"      <DefineConstants>$(DefineConstants);{symbols}</DefineConstants>\n");
        x.Append("    </PropertyGroup>\n");
        string noProtected = $"The F# bindings of {BindingsLibrary} are public: F# has no protected access, so Visibility ProtectedInternal cannot be followed.";
        x.Append($"    <Warning Code=\"ASM0150\" Condition=\"'$(Language)' == 'F#' and '$(_AsmBindingsActive_{s})' == 'true' and '$(_AsmBindingsVisibility_{s})' == 'ProtectedInternal'\" Text=\"{EscapeMessage(noProtected)}\" />\n");
        string noSpans = $"The F# bindings of {BindingsLibrary} have no span overloads (SpanOverloads is a C# option): pin a span with fixed and pass the pointer and its length.";
        x.Append($"    <Warning Code=\"ASM0150\" Condition=\"'$(Language)' == 'F#' and '$(_AsmBindingsActive_{s})' == 'true' and ('$(_AsmBindingsSpanOverloadsText_{s})' == 'true' or '$(_AsmBindingsSpanOverloadsPropertyText_{s})' == 'true')\" Text=\"{EscapeMessage(noSpans)}\" />\n");
        x.Append("  </Target>\n\n");

        // F#'s switch: no generator, so the baseline NuGet made a Compile item stays unless the
        // bindings are off. Kept, it moves to CompileBefore: NuGet appends a preprocessed content
        // file after the project's own files, where F#'s compile order would hide it from them
        // (measured 2026-11-28: Program.fs, then chainadd.fs, FS0039); the F# SDK puts
        // CompileBefore items first. The library joins the libraries the project has.
        x.Append($"  <Target Name=\"_AsmPackageFSharpBindings_{s}\" AfterTargets=\"RunProduceContentAssets\" Condition=\"{fsharpGate}\">\n");
        x.Append("    <ItemGroup>\n");
        x.Append($"      <_AsmPackageFSharpBindingsSource_{s} Include=\"@(Compile)\" Condition=\"'%(Compile.NuGetPackageId)' == '{id}' and '%(Compile.Filename)%(Compile.Extension)' == '{library}.fs'\" />\n");
        x.Append($"      <Compile Remove=\"@(_AsmPackageFSharpBindingsSource_{s})\" />\n");
        x.Append("    </ItemGroup>\n");
        x.Append($"    <ItemGroup Condition=\"'@(_AsmPackageFSharpBindingsSource_{s})' != '' and '$(AsmGenerateBindings)' != 'false'\">\n");
        x.Append($"      <CompileBefore Include=\"@(_AsmPackageFSharpBindingsSource_{s})\" />\n");
        x.Append($"      <_AsmBindingsLibrary Include=\"{library}\" />\n");
        x.Append("    </ItemGroup>\n");
        x.Append("  </Target>\n\n");

        // The switch: the baseline NuGet made a Compile item is this package's; with the
        // generator on (or the bindings off) it steps aside, and with the generator on the API
        // file and this package's generator go to the compiler instead.
        string apiFile = $"$([MSBuild]::NormalizePath('$(MSBuildThisFileDirectory)', '..', '..', '{Xml(BindingsApiFile)}'))";
        string generator = $"$([MSBuild]::NormalizePath('$(MSBuildThisFileDirectory)', '..', '..', '{Xml(BindingsGenerator)}'))";
        x.Append($"  <Target Name=\"_AsmPackageBindings_{s}\" AfterTargets=\"RunProduceContentAssets\" DependsOnTargets=\"_AsmBindingsSwitch\" Condition=\"{gate}\">\n");
        x.Append("    <ItemGroup>\n");
        x.Append($"      <_AsmPackageBindingsSource_{s} Include=\"@(Compile)\" Condition=\"'%(Compile.NuGetPackageId)' == '{id}' and '%(Compile.Filename)%(Compile.Extension)' == '{library}.cs'\" />\n");
        x.Append("    </ItemGroup>\n");
        x.Append("    <PropertyGroup>\n");
        x.Append($"      <_AsmPackageBindingsOn_{s} Condition=\"'@(_AsmPackageBindingsSource_{s})' != '' and '$(AsmGenerateBindings)' != 'false'\">true</_AsmPackageBindingsOn_{s}>\n");
        x.Append("    </PropertyGroup>\n");
        x.Append($"    <ItemGroup Condition=\"'@(_AsmPackageBindingsSource_{s})' != '' and ('$(_AsmPackageBindingsOn_{s})' != 'true' or '$(_AsmBindingsGenerate)' == 'true')\">\n");
        x.Append($"      <Compile Remove=\"@(_AsmPackageBindingsSource_{s})\" />\n");
        x.Append("    </ItemGroup>\n");
        x.Append($"    <ItemGroup Condition=\"'$(_AsmPackageBindingsOn_{s})' == 'true'\">\n");
        x.Append($"      <_AsmBindingsLibrary Include=\"{library}\" />\n");
        x.Append("    </ItemGroup>\n");
        x.Append($"    <ItemGroup Condition=\"'$(_AsmPackageBindingsOn_{s})' == 'true' and '$(_AsmBindingsGenerate)' == 'true'\">\n");
        x.Append($"      <AdditionalFiles Include=\"{apiFile}\" AsmApiFile=\"true\"");
        foreach (string name in ShapeSettings.ItemMetadataNames)
        {
            x.Append($"\n                       AsmBindings{name}=\"@(_AsmBindingsItem_{s}->'%({name})')\"");
        }

        x.Append(" />\n");
        x.Append($"      <_AsmBindingsGeneratorCandidate Include=\"{generator}\" Version=\"{Xml(BindingsGeneratorVersion)}\" />\n");
        x.Append("    </ItemGroup>\n");
        // Unsafe code: the pointer parameters and the string wrappers' buffers. Set, not
        // defaulted: the .NET SDK has already set it false (measured with the SDK's own targets).
        x.Append($"    <PropertyGroup Condition=\"'$(_AsmPackageBindingsOn_{s})' == 'true'\">\n");
        x.Append("      <AllowUnsafeBlocks>true</AllowUnsafeBlocks>\n");
        x.Append("    </PropertyGroup>\n");
        x.Append("  </Target>\n\n");
        AppendUnavailable(x, s, id, library, apiFile, generator);
        x.Append(SharedBindingsTargets);
    }

    /// <summary>
    /// Appends the target that makes a use of the bindings in a C# project below .NET 7 an ASM0151
    /// at the name, where the compiler alone says CS0103, CS0246 or CS0400 (OpenBugs OB-6, found
    /// 2026-11-28): such a project gets no bindings (they need .NET 7 and C# 11; the content folder
    /// is net7.0), and nothing said so.
    /// </summary>
    /// <param name="x">Where to write.</param>
    /// <param name="s">The package id as part of an MSBuild name.</param>
    /// <param name="id">The package id, XML-escaped.</param>
    /// <param name="library">The library's import name, XML-escaped.</param>
    /// <param name="apiFile">The API file's full path, as an MSBuild expression.</param>
    /// <param name="generator">The bindings generator assembly's full path, as an MSBuild expression.</param>
    /// <remarks>
    /// <para>
    /// The gate is a word search of the project's Compile items for the bindings namespace's first
    /// part (the resolved namespace of the tokens target: the AsmBindings item's, else the
    /// library's), as the shared switch searches for AsmLibrary: no compiler, milliseconds, and a
    /// whole word, so a project's own import named ChainaddAddInts does not open it. Only then the
    /// API file joins the compile, marked with the project's target framework and this package as
    /// its origin, with the generator assembly as a candidate of the shared pick; its
    /// UnavailableBindingsAnalyzer reports only names that bind to nothing, so a project that
    /// names the word for its own code builds as before.
    /// </para>
    /// <para>
    /// The assembly carries the generator too, which then adds its [AsmLibrary] attribute source
    /// (internal) and skips the marked file. The gate keeps that out of every project that never
    /// names the bindings. AsmGenerateBindings=false turns this off with the rest.
    /// </para>
    /// </remarks>
    private void AppendUnavailable(StringBuilder x, string s, string id, string library, string apiFile, string generator)
    {
        const string gate = "'$(UsingAsmFoundationSdk)' != 'true' and '$(Language)' == 'C#' and '$(AsmGenerateBindings)' != 'false'";
        x.Append("  <!--\n");
        x.Append($"    Below .NET 7 a C# project gets none of {library}'s bindings: they need Utf8StringMarshaller and\n");
        x.Append("    C# 11, and their content folder is net7.0. Where its sources name the bindings' namespace (a\n");
        x.Append("    word search, no compiler), the API file joins the compile marked unavailable, with the\n");
        x.Append("    generator's assembly, whose UnavailableBindingsAnalyzer reports ASM0151 at each name that\n");
        x.Append("    binds to nothing: why it is missing, and what to do. A project with imports of its own\n");
        x.Append("    builds as before.\n");
        x.Append("  -->\n");
        x.Append($"  <Target Name=\"_AsmPackageBindingsUnavailable_{s}\" AfterTargets=\"RunProduceContentAssets\" DependsOnTargets=\"_AsmPackageBindingsTokens_{s}\" Condition=\"{gate}\">\n");
        x.Append("    <PropertyGroup>\n");
        // The namespace's first part: what every use says (Chainadd.Add.AddInts, using Chainadd;).
        x.Append($"      <_AsmBindingsWord_{s}>$([System.Text.RegularExpressions.Regex]::Replace('$(_AsmBindingsNamespace_{s})', '\\..*$', ''))</_AsmBindingsWord_{s}>\n");
        x.Append($"      <_AsmBindingsNamed_{s} Condition=\"'$(_AsmBindingsActive_{s})' != 'true' and '$(_AsmBindingsWord_{s})' != '' and Exists('%(Compile.FullPath)') and $([System.Text.RegularExpressions.Regex]::IsMatch($([System.IO.File]::ReadAllText('%(Compile.FullPath)')), '\\b$(_AsmBindingsWord_{s})\\b'))\">true</_AsmBindingsNamed_{s}>\n");
        x.Append("    </PropertyGroup>\n");
        x.Append($"    <ItemGroup Condition=\"'$(_AsmBindingsNamed_{s})' == 'true'\">\n");
        x.Append($"      <AdditionalFiles Include=\"{apiFile}\" AsmApiFile=\"true\" {ShapeSettings.UnavailableMetadata}=\"$(TargetFramework)\" {ShapeSettings.OriginMetadata}=\"the package {id}\"");
        foreach (string name in ShapeSettings.ItemMetadataNames)
        {
            x.Append($"\n                       AsmBindings{name}=\"@(_AsmBindingsItem_{s}->'%({name})')\"");
        }

        x.Append(" />\n");
        x.Append($"      <_AsmBindingsGeneratorCandidate Include=\"{generator}\" Version=\"{Xml(BindingsGeneratorVersion)}\" />\n");
        x.Append("    </ItemGroup>\n");
        x.Append("  </Target>\n\n");
    }

    /// <summary>Appends the properties that set a setting's canonical value from a text, case-insensitively (MSBuild compares strings so).</summary>
    /// <param name="x">Where to write.</param>
    /// <param name="value">The property that receives the value.</param>
    /// <param name="text">The property holding the text.</param>
    /// <param name="values">The setting's values, or null for true/false.</param>
    /// <param name="onlyIfEmpty">Whether to set it only when no value is set yet (the property after the item).</param>
    private static void AppendCanonical(StringBuilder x, string value, string text, string[]? values, bool onlyIfEmpty)
    {
        string guard = onlyIfEmpty ? $"'$({value})' == '' and " : "";
        foreach (string option in values ?? new[] { "true", "false" })
        {
            x.Append($"      <{value} Condition=\"{guard}'$({text})' == '{option}'\">{option}</{value}>\n");
        }
    }

    /// <summary>A message as the text of an MSBuild element or attribute: MSBuild's special characters escaped except $( ) of the properties it names, then XML.</summary>
    /// <param name="message">The message, which may name properties as $(Name).</param>
    /// <returns>The escaped text.</returns>
    /// <remarks>Only ' and ; and % and @ are escaped (the SDK's messages hold no * or ?): the $(…) references must stay expandable.</remarks>
    private static string EscapeMessage(string message) =>
        Xml(message.Replace("%", "%25").Replace("@", "%40").Replace(";", "%3B").Replace("'", "%27"));

    /// <summary>
    /// The C# bindings' shared targets, written word for word into every asm package with bindings
    /// and kept identical in AsmFoundation.Sdk's consumer targets (a test compares them). MSBuild
    /// keeps the last definition of a target name, so whichever copy wins must do exactly this:
    /// THEIR NAMES AND MEANINGS NEVER CHANGE.
    /// </summary>
    internal const string SharedBindingsTargets =
        "  <!--\n" +
        "    The C# bindings' shared targets. AsmFoundation.Sdk's consumer targets and every asm package\n" +
        "    with bindings carry these three, word for word, and MSBuild keeps the last definition it\n" +
        "    imports: THEIR NAMES AND MEANINGS NEVER CHANGE.\n" +
        "    _AsmBindingsSwitch: _AsmBindingsGenerate is true when a Compile item says AsmLibrary, the\n" +
        "    attribute's name (a word search, no compiler; a missing file is skipped): the bindings\n" +
        "    generator then writes the bindings, and the written baselines step aside.\n" +
        "    _AsmCheckBindingsItems: ASM0140 for each AsmBindings item that names none of the libraries\n" +
        "    the project has bindings for (the _AsmBindingsLibrary items the SDK and the packages add).\n" +
        "    _AsmPickBindingsGenerator: the newest generator candidate (_AsmBindingsGeneratorCandidate,\n" +
        "    with Version) becomes the one Analyzer: two would each write every library's bindings\n" +
        "    (CS0101, CS0102, measured). A cross join, not a running maximum: a batched property never\n" +
        "    sees its value from the previous batch (measured).\n" +
        "  -->\n" +
        "  <Target Name=\"_AsmBindingsSwitch\">\n" +
        "    <PropertyGroup>\n" +
        "      <_AsmBindingsGenerate Condition=\"Exists('%(Compile.FullPath)') and $([System.IO.File]::ReadAllText('%(Compile.FullPath)').Contains('AsmLibrary'))\">true</_AsmBindingsGenerate>\n" +
        "    </PropertyGroup>\n" +
        "  </Target>\n" +
        "  <Target Name=\"_AsmCheckBindingsItems\" BeforeTargets=\"CoreCompile\"\n" +
        "          Condition=\"'@(AsmBindings)' != '' and '$(AsmGenerateBindings)' != 'false' and '$(UsingAsmFoundationSdk)' != 'true' and '$(Language)' == 'C#' and '$(TargetFrameworkIdentifier)' == '.NETCoreApp' and $([MSBuild]::VersionGreaterThanOrEquals('$(TargetFrameworkVersion.TrimStart(`vV`))', '7.0'))\">\n" +
        "    <ItemGroup>\n" +
        "      <_AsmBindingsCheck Include=\"@(AsmBindings)\" Known=\";@(_AsmBindingsLibrary);\" />\n" +
        "      <_AsmBindingsCheck Known=\"$([System.String]::Copy('%(Known)').ToLowerInvariant())\" Name=\";$([System.String]::Copy('%(Identity)').ToLowerInvariant());\" />\n" +
        "      <_AsmBindingsUnknown Include=\"@(_AsmBindingsCheck)\" Condition=\"!$([System.String]::Copy('%(Known)').Contains('%(Name)'))\" />\n" +
        "    </ItemGroup>\n" +
        "    <PropertyGroup>\n" +
        "      <_AsmBindingsKnownList>@(_AsmBindingsLibrary->Distinct(), ', ')</_AsmBindingsKnownList>\n" +
        "      <_AsmBindingsKnownList Condition=\"'$(_AsmBindingsKnownList)' == ''\">none</_AsmBindingsKnownList>\n" +
        "    </PropertyGroup>\n" +
        "    <Error Code=\"ASM0140\" Condition=\"'@(_AsmBindingsUnknown)' != ''\" Text=\"&lt;AsmBindings Include=&quot;%(_AsmBindingsUnknown.Identity)&quot; /&gt; names no asm library this project references with PROTO or STRUCT lines%3B it references $(_AsmBindingsKnownList)\" />\n" +
        "    <ItemGroup>\n" +
        "      <_AsmBindingsCheck Remove=\"@(_AsmBindingsCheck)\" />\n" +
        "      <_AsmBindingsUnknown Remove=\"@(_AsmBindingsUnknown)\" />\n" +
        "    </ItemGroup>\n" +
        "  </Target>\n" +
        "  <Target Name=\"_AsmPickBindingsGenerator\" BeforeTargets=\"CoreCompile\" Condition=\"'@(_AsmBindingsGeneratorCandidate)' != ''\">\n" +
        "    <ItemGroup>\n" +
        "      <_AsmGeneratorOther Include=\"@(_AsmBindingsGeneratorCandidate)\" />\n" +
        "      <_AsmGeneratorRival Include=\"@(_AsmBindingsGeneratorCandidate)\" RivalVersion=\"%(_AsmGeneratorOther.Version)\" />\n" +
        "      <_AsmGeneratorBeaten Include=\"@(_AsmGeneratorRival)\" Condition=\"$([MSBuild]::VersionGreaterThan('%(_AsmGeneratorRival.RivalVersion)', '%(_AsmGeneratorRival.Version)'))\" />\n" +
        "      <_AsmGeneratorNewest Include=\"@(_AsmBindingsGeneratorCandidate)\" Exclude=\"@(_AsmGeneratorBeaten)\" />\n" +
        "    </ItemGroup>\n" +
        "    <PropertyGroup>\n" +
        "      <_AsmPickedBindingsGenerator>%(_AsmGeneratorNewest.Identity)</_AsmPickedBindingsGenerator>\n" +
        "    </PropertyGroup>\n" +
        "    <ItemGroup>\n" +
        "      <Analyzer Include=\"$(_AsmPickedBindingsGenerator)\" />\n" +
        "      <_AsmGeneratorOther Remove=\"@(_AsmGeneratorOther)\" />\n" +
        "      <_AsmGeneratorRival Remove=\"@(_AsmGeneratorRival)\" />\n" +
        "      <_AsmGeneratorBeaten Remove=\"@(_AsmGeneratorBeaten)\" />\n" +
        "      <_AsmGeneratorNewest Remove=\"@(_AsmGeneratorNewest)\" />\n" +
        "    </ItemGroup>\n" +
        "  </Target>\n";

    /// <summary>A package id as part of an MSBuild name: letters and digits kept, everything else "_".</summary>
    /// <param name="id">The package id.</param>
    /// <returns>For example "Acme_Crc" for Acme.Crc.</returns>
    internal static string Sanitize(string id) => new string(id.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

    /// <summary>Text for an XML attribute or element.</summary>
    /// <param name="text">The text.</param>
    /// <returns>With &amp; &lt; &gt; &quot; escaped.</returns>
    private static string Xml(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    /// <summary>
    /// One C# line as one item of WriteLinesToFile's Lines: MSBuild-escaped (so ; $ @ % ' * ?
    /// stay literal and no item splits), leading spaces as %20 (MSBuild trims each item, which
    /// would lose the indentation), then XML-escaped for the attribute.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns>The item text.</returns>
    private static string EscapeLine(string line)
    {
        int indent = line.Length - line.TrimStart(' ').Length;
        return string.Concat(Enumerable.Repeat("%20", indent)) + EscapeText(line.Substring(indent));
    }

    /// <summary>MSBuild's escaping of the characters it reads specially, then XML escaping.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The escaped text.</returns>
    private static string EscapeText(string text)
    {
        var escaped = new StringBuilder();
        foreach (char c in text)
        {
            switch (c)
            {
                case '%': escaped.Append("%25"); break;
                case '$': escaped.Append("%24"); break;
                case '@': escaped.Append("%40"); break;
                case ';': escaped.Append("%3B"); break;
                case '\'': escaped.Append("%27"); break;
                case '*': escaped.Append("%2A"); break;
                case '?': escaped.Append("%3F"); break;
                default: escaped.Append(c); break;
            }
        }

        return Xml(escaped.ToString());
    }
}
