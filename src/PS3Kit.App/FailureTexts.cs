using System.Resources;
using PS3Kit.App.Errors;
using PS3Kit.Core.Queue;

namespace PS3Kit.App;

/// <summary>Portuguese text of each <see cref="FailureKind"/> (key PartFailure_&lt;Kind&gt; in Strings.resx). The exception never reaches the screen.</summary>
public static class FailureTexts
{
    public static readonly ResourceManager Resources = new("PS3Kit.App.Strings", typeof(FailureTexts).Assembly);

    public static string For(PartFailure failure)
    {
        var text = Resources.GetString("PartFailure_" + failure.Kind, Format.PtBr)
            ?? throw new InvalidOperationException($"Falta o texto da falha {failure.Kind} em Strings.resx.");
        return failure.Kind == FailureKind.Space
            ? string.Format(Format.PtBr, text, (failure.FreeGb ?? 0).ToString("0.0", Format.PtBr), (failure.NeededGb ?? 0).ToString("0.0", Format.PtBr))
            : text;
    }

    /// <summary>The screen text, with the technical detail written to the error record (never on screen).</summary>
    /// <remarks>A failed game reports the same failure for each of its parts: it is recorded once.</remarks>
    public static string ForScreenAndLog(PartFailure failure, string title, ISet<PartFailure> logged)
    {
        var text = For(failure);
        if (failure.Error is { } e && logged.Add(failure))
            ErrorLog.Default.Write(new ErrorInfo($"{title}: {text}", "", text, ErrorText.DetailsOf(e)), e);
        return text;
    }
}
