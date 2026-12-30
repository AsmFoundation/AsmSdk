using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>Something in a text that cannot be what its author wants, with the place to mark.</summary>
/// <param name="word">The word to mark.</param>
/// <param name="why">The reason, as a part of a sentence that begins before it.</param>
public sealed class AsmObstacle(AsmWord word, string why)
{
    /// <summary>The word to mark. In a translated text it stands for the instruction that the translation was made from.</summary>
    public AsmWord Word { get; } = word;
    /// <summary>The reason, as a part of a sentence that begins before it. It says what to do where something can be done.</summary>
    public string Why { get; } = why;
}

/// <summary>What one text is on one system: itself, or its translation, with the registers that C#'s values get there.</summary>
/// <remarks>
/// The editor's checks and the build step both begin here, so what the editor has nothing against is what the build puts
/// into the program.
/// </remarks>
public sealed class AsmVersion
{
    /// <summary>Notes the result for a system.</summary>
    /// <param name="system">The system.</param><param name="text">The text for it; null when it was refused.</param><param name="refusal">Why it was refused; null when it was not.</param>
    private AsmVersion(AsmSystem system, AsmText? text, AsmObstacle? refusal)
    {
        System = system;
        Text = text;
        Refusal = refusal;
    }

    /// <summary>The system.</summary>
    public AsmSystem System { get; }
    /// <summary>The assembly for the system: the text from the file where it can stay as it is, otherwise a translation. Null when there is none.</summary>
    public AsmText? Text { get; }
    /// <summary>Why the text could not be translated for the system; null when it could, or when it needed no translation.</summary>
    public AsmObstacle? Refusal { get; }
    /// <summary>The registers of C#'s values under the system's calling convention.</summary>
    /// <exception cref="System.NullReferenceException">There is no text, because it was refused.</exception>
    public AsmPlan Plan => field ??= new AsmPlan(Text!, System, Text!.ThroughMemory);

    /// <summary>A text on every system that it runs on.</summary>
    /// <param name="text">A text from the file.</param>
    /// <returns>The system that it was written for comes first. A text that closer ones replace everywhere has none.</returns>
    public static IReadOnlyList<AsmVersion> Of(AsmText text)
    {
        IEnumerable<AsmSystem> systems = text.Assignment is { } block ? AsmGroup.Of(block).Systems(block)
            : !text.Block && text.Value.Parent?.Parent?.Parent is ElementAccessExpressionSyntax value ? AsmGroup.Systems(value)
            : AsmSpelling.Systems.Where(s => AsmSpelling.Closeness(text.Target, s) > 0);
        return [.. systems.OrderBy(s => s == text.System ? 0 : 1).Select(s => For(text, s))];
    }

    /// <summary>A text on one system.</summary>
    /// <param name="text">A text from the file.</param><param name="system">A system that its word stands for.</param>
    /// <returns>The version, or the reason why there is none.</returns>
    public static AsmVersion For(AsmText text, AsmSystem system)
    {
        if (system == text.System) return new AsmVersion(system, text, null);
        (AsmText? other, AsmObstacle? refusal) = system == AsmSystem.Windows ? AsmWindows.Translate(text) : AsmArm64.Translate(text);
        return new AsmVersion(system, other, refusal);
    }
}
