namespace PS3Kit.App.Errors;

/// <summary>An error for the user in four parts; only <see cref="Details"/> may hold technical text.</summary>
public sealed record ErrorInfo(string What, string Safe, string Do, string Details);
