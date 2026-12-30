using System;
using System.IO;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace AsmFoundation.Sdk.InlineAssembly.Tasks;

/// <summary>Runs the package's build step, a .NET program, and logs what it says as MSBuild's own errors and warnings.</summary>
/// <remarks>
/// Not MSBuild's Exec: that adds "the command exited with code 1" to every error of the program, a second entry in everybody's error
/// list that says nothing. And when told to ignore the exit code it lets the build go on into the compiler with the files of an earlier build.
/// </remarks>
public sealed class AsmInlineStep : ToolTask
{
    /// <summary>The dotnet program that builds the project: the build step runs on the same .NET.</summary>
    [Required]
    public string Dotnet { get; set; } = "";

    /// <summary>The build step's DLL in the package.</summary>
    [Required]
    public string Step { get; set; } = "";

    /// <summary>The folder with the compiler library of the .NET SDK. Needed with <see cref="Settings"/>.</summary>
    public string Compiler { get; set; } = "";

    /// <summary>The file with the project's settings: makes the machine code and the copies for the compiler.</summary>
    public string Settings { get; set; } = "";

    /// <summary>A finished program of NativeAOT: puts the machine code into it. Used instead of <see cref="Settings"/>.</summary>
    public string Program { get; set; } = "";

    /// <summary>The program's name, for MSBuild's messages.</summary>
    protected override string ToolName => Path.GetFileName(Dotnet);

    /// <summary>What it says is a message for whoever asks with -v:normal, unless it is worded as an error or a warning.</summary>
    protected override MessageImportance StandardOutputLoggingImportance => MessageImportance.Normal;

    /// <summary>The same for what .NET itself says when the program cannot start; <see cref="HandleTaskExecutionErrors"/> tells where to look.</summary>
    protected override MessageImportance StandardErrorLoggingImportance => MessageImportance.Normal;

    /// <summary>Where the program is.</summary>
    /// <returns>The full path; ToolTask says it when nothing is there.</returns>
    protected override string GenerateFullPathToTool() => Dotnet;

    /// <summary>Writes the command line.</summary>
    /// <returns>The step's DLL and what it has to do.</returns>
    protected override string GenerateCommandLineCommands()
    {
        var line = new CommandLineBuilder();
        line.AppendFileNameIfNotNull(Step);
        if (Program.Length > 0)
        {
            line.AppendSwitch("--patch");
            line.AppendFileNameIfNotNull(Program);
        }
        else
        {
            line.AppendSwitch("--compiler");
            line.AppendFileNameIfNotNull(Compiler);
            line.AppendFileNameIfNotNull(Settings);
        }

        return line.ToString();
    }

    /// <summary>Checks what MSBuild's Required attribute cannot say.</summary>
    /// <returns>False, with an error, when the task was asked for nothing.</returns>
    protected override bool ValidateParameters()
    {
        if ((Program.Length > 0) != (Settings.Length > 0)) return base.ValidateParameters();
        Log.LogError(null, "ASM0298", null, null, 0, 0, 0, 0, "AsmInlineStep needs either Settings or Program, which is a mistake of the package and not of the project");
        return false;
    }

    /// <summary>What a failure looks like: the step's own errors, or one of ours when it could not even begin.</summary>
    /// <returns>False, always: the build stops here.</returns>
    protected override bool HandleTaskExecutionErrors()
    {
        if (!Log.HasLoggedErrors)
            Log.LogError(null, "ASM0296", null, null, 0, 0, 0, 0, "The build step for assembly in C# could not be started (exit code {0}). Run the build with -v:normal to see what {1} said.", ExitCode, Dotnet);
        return false;
    }
}
