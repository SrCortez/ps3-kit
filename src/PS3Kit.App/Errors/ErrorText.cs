using PS3Kit.Core.Transfer;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Errors;

/// <summary>Turns an exception into the four parts for the user: what was happening (the caller's phrase), and what to do.</summary>
public static class ErrorText
{
    public static ErrorInfo For(Exception e, string what) => new(what, "", DoFor(e), DetailsOf(e));

    /// <summary>Type, message, stack and the inner exceptions (often the real cause): the only part that keeps the technical text.</summary>
    internal static string DetailsOf(Exception e) => e.ToString().TrimEnd();

    /// <summary>
    /// True when the exception was thrown by this program's own code, whose messages are in Portuguese: the BCL and WPF throw the
    /// same types with English messages, and those must stay in the details.
    /// </summary>
    private static bool ThrownByOurCode(Exception e) =>
        e.TargetSite?.DeclaringType?.Assembly.GetName().Name is "PS3Kit.Core" or "PS3Kit.App";

    /// <summary>True when the exception's message is already ours, in Portuguese, and says what to do.</summary>
    internal static bool HasOwnText(Exception e) =>
        e is WebManUnreachableException or TransferIncompleteException
        || (e is InvalidOperationException or InvalidDataException or IOException && !string.IsNullOrWhiteSpace(e.Message) && ThrownByOurCode(e));

    private static string DoFor(Exception e)
    {
        if (HasOwnText(e)) return e.Message;

        switch ((uint)e.HResult)
        {
            case 0x80070070 or 0x80070027: return Strings.Error_DoDiskFull;
            case 0x80070020 or 0x80070021: return Strings.Error_DoInUse;
        }

        return e switch
        {
                        UnauthorizedAccessException => Strings.Error_DoNoPermission,
            PathTooLongException => Strings.Error_DoPathTooLong,
            HttpRequestException => Strings.Error_DoNetwork,
            TaskCanceledException { CancellationToken.IsCancellationRequested: false } => Strings.Error_DoNetwork,
            _ => Strings.Error_DoUnknown,
        };
    }
}
