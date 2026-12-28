namespace PS3Kit.Core;

/// <summary>
/// Os textos do núcleo que chegam à tela, nas três línguas do programa, lado a lado no ponto em que são usados. Quem escolhe
/// a língua é o programa, uma vez, ao abrir; sem escolha, português.
/// </summary>
public static class Say
{
    /// <summary>"pt", "en" ou "es".</summary>
    public static string Language { get; set; } = "pt";

    public static string In(string portuguese, string english, string spanish) => Language switch
    {
        "en" => english,
        "es" => spanish,
        _ => portuguese,
    };
}
