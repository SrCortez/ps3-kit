namespace PS3Kit.Core.About;

/// <summary>One line of the credits: what we use, who owns it, where it lives and under which license.</summary>
public sealed record CreditLine(string What, string Owner, string Address, string License)
{
    /// <summary>O que o leitor de tela diz para a linha.</summary>
    public override string ToString() => $"{What} — {Owner} — {License}";
}

/// <summary>Credits for the "Sobre" window.</summary>
public static class Credits
{
    /// <summary>Libraries that ship inside the program.</summary>
    public static IReadOnlyList<CreditLine> Bundled() =>
    [
        new("FluentFTP (envio por FTP ao PS3)", "Robin Rodricks e colaboradores",
            "github.com/robinrodricks/FluentFTP", "MIT"),
        new("CommunityToolkit.Mvvm (base da tela)", "Microsoft / .NET Foundation",
            "github.com/CommunityToolkit/dotnet", "MIT"),
        new(".NET (base do programa)", "Microsoft",
            "github.com/dotnet/dotnet", "MIT"),
        new("WPF (janelas do programa)", "Microsoft",
            "github.com/dotnet/wpf", "MIT"),
        new("Formato da imagem de disco de PS3 (aprendido no código do makeps3iso)", "Estwald (Hermes); cópia mantida por bucanero",
            "github.com/bucanero/ps3iso-utils", "GPL-3.0"),
    ];
}
