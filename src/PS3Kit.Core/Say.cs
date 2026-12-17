namespace PS3Kit.Core;

/// <summary>
/// Os textos do núcleo que chegam à tela, nas duas línguas do programa, lado a lado no ponto em que são usados. Quem escolhe
/// a língua é o programa, uma vez, ao abrir; sem escolha, português.
/// </summary>
public static class Say
{
    public static bool English { get; set; }

    public static string In(string portuguese, string english) => English ? english : portuguese;
}
