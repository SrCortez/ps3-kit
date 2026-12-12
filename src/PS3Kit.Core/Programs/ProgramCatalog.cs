using System.Text.RegularExpressions;

namespace PS3Kit.Core.Programs;

/// <summary>
/// Um programa livre para o PS3 que o PS3 Kit indica. <paramref name="AssetPattern"/> nulo = o programa não baixa, só abre a
/// página do autor (falta licença conferida, publicação no GitHub ou soma publicada).
/// </summary>
/// <param name="Repo">"autor/repositório" no GitHub: a única origem aceita.</param>
/// <param name="AssetPattern">Expressão que o nome do arquivo da publicação precisa casar por inteiro.</param>
/// <param name="GameFolder">Pasta do programa em <c>/dev_hdd0/game/</c>, quando conhecida, para ler a versão instalada.</param>
/// <param name="Caution">Aviso que a pessoa precisa aceitar antes de baixar; nulo = nenhum.</param>
public sealed record Ps3Program(string Id, string Name, string Purpose, string Author, string License, string Repo,
    string? AssetPattern = null, string? GameFolder = null, string? Caution = null, bool IsWebMan = false)
{
    public bool CanDownload => AssetPattern is not null;
    public string ReleasesPage => $"https://github.com/{Repo}/releases";
    /// <summary>O único começo de endereço de onde um arquivo deste programa pode vir.</summary>
    public string DownloadPrefix => $"https://github.com/{Repo}/releases/download/";
    public bool Matches(string assetName) =>
        AssetPattern is not null && Regex.IsMatch(assetName, "^(?:" + AssetPattern + ")$", RegexOptions.CultureInvariant);
}

/// <summary>
/// A lista. Dados conferidos na API pública do GitHub em 12/12/2026 (licença do repositório, nome do arquivo, soma publicada).
/// Nunca entram: lojas e baixadores de jogos, HEN, firmware, pacotes de licença, BIOS, programas de trapaça.
/// </summary>
public static class ProgramCatalog
{
    public const string WebManCaution =
        "O webMAN MOD é a peça de que o PS3 Kit depende. Se a atualização falhar no meio, o PS3 pode ficar sem ele até você " +
        "reinstalar pelo pendrive. Tenha esse pendrive à mão. Depois de instalar, abra o instalador no menu do PS3 e reinicie o console.";

    public static readonly IReadOnlyList<Ps3Program> All =
    [
        new("webman", "webMAN MOD (atualização)", "A peça que recebe os arquivos e instala. Atualize quando houver versão nova.",
            "aldostools", "GPL-3.0", "aldostools/webMAN-MOD", @"webMAN_MOD_[\d.]+[a-z]?_Installer\.pkg", Caution: WebManCaution, IsWebMan: true),
        new("ps2-launcher", "PS2 Classics Launcher", "Necessário para abrir jogos de PS2 (.BIN.ENC) pelo webMAN.",
            "aldostools", "GPL-3.0", "aldostools/webMAN-MOD", @"PS2_Classics_Launcher\.pkg"),
        new("psp-remasters", "PSP Remasters Launcher", "Necessário para abrir jogos de PSP pelo webMAN.",
            "aldostools", "GPL-3.0", "aldostools/webMAN-MOD", @"PSP_Remasters_Launcher\.pkg"),
        new("psp-minis", "PSP Minis Launcher", "Alternativa para jogos de PSP que não abrem pelo Remasters.",
            "aldostools", "GPL-3.0", "aldostools/webMAN-MOD", @"PSP_Minis_Launcher\.pkg"),
        new("prepiso", "prepISO", "Faz o PS3 enxergar jogos em HD externo formatado em NTFS ou exFAT.",
            "aldostools", "GPL-3.0", "aldostools/webMAN-MOD", @"prepISO_[\d.]+\.pkg"),
        new("ezremote", "ezRemote Client", "O PS3 busca arquivos de uma pasta compartilhada do PC (FTP, SMB, WebDAV) e os instala.",
            "cy33hc", "GPL-3.0", "cy33hc/ps3-ezremote-client", @"ps3-ezremote-client\.pkg"),
        // Só a página: a publicação é antiga e o GitHub não informa a soma do arquivo.
        new("irisman", "IRISMAN", "Vitrine de jogos com capas e gerenciador de arquivos, no próprio PS3.",
            "aldostools", "GPL-3.0", "aldostools/IRISMAN", GameFolder: "IRISMAN00"),
        // Só a página: não há publicação de versões no GitHub.
        new("movian", "Movian", "Tocador de vídeo e música para o PS3.",
            "andoma", "GPL-3.0", "andoma/movian"),
        // Só a página: licença não identificada.
        new("capas", "Capas e complementos do webMAN", "Pacotes de capas para a lista de jogos do webMAN.",
            "aldostools", "não identificada", "aldostools/Resources"),
    ];
}
