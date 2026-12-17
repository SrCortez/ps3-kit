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
        new(Say.In("FluentFTP (envio por FTP ao PS3)", "FluentFTP (sending to the PS3 by FTP)"), Say.In("Robin Rodricks e colaboradores", "Robin Rodricks and contributors"),
            "github.com/robinrodricks/FluentFTP", "MIT"),
        new(Say.In("CommunityToolkit.Mvvm (base da tela)", "CommunityToolkit.Mvvm (base of the screens)"), "Microsoft / .NET Foundation",
            "github.com/CommunityToolkit/dotnet", "MIT"),
        new(Say.In(".NET (base do programa)", ".NET (base of the program)"), "Microsoft",
            "github.com/dotnet/dotnet", "MIT"),
        new(Say.In("WPF (janelas do programa)", "WPF (the program's windows)"), "Microsoft",
            "github.com/dotnet/wpf", "MIT"),
        new(Say.In("Formato da imagem de disco de PS3 (aprendido no código do makeps3iso)", "PS3 disc image format (learned from the makeps3iso code)"), Say.In("Estwald (Hermes); cópia mantida por bucanero", "Estwald (Hermes); copy maintained by bucanero"),
            "github.com/bucanero/ps3iso-utils", "GPL-3.0"),
    ];
}
