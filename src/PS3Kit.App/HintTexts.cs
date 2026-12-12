using System.Resources;
using PS3Kit.Core.Connect;

namespace PS3Kit.App;

/// <summary>Texto, no idioma do programa, de cada dica de diagnóstico (chave Hint_&lt;Nome&gt; em Strings.resx).</summary>
public static class HintTexts
{
    public static readonly ResourceManager Resources = new("PS3Kit.App.Strings", typeof(HintTexts).Assembly);

    public static string For(Hint hint) => For(hint, Strings.Culture);

    public static string For(Hint hint, System.Globalization.CultureInfo? culture) => Resources.GetString("Hint_" + hint, culture)
        ?? throw new InvalidOperationException($"Falta o texto da dica {hint} em Strings.resx.");
}
