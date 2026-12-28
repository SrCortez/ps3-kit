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
    public static string WebManCaution => Say.In(
        "O webMAN MOD é a peça de que o PS3 Kit depende. Se a atualização falhar no meio, o PS3 pode ficar sem ele até você " +
        "reinstalar pelo pendrive. Tenha esse pendrive à mão. Depois de instalar, abra o instalador no menu do PS3 e reinicie o console.",
        "webMAN MOD is the piece PS3 Kit depends on. If the update fails halfway, the PS3 may be left without it until you " +
        "reinstall it from the USB drive. Keep that drive at hand. After installing, open the installer in the PS3 menu and restart the console.", "PS3 Kit depende de webMAN MOD para funcionar. Si la actualización falla a la mitad, la PS3 puede quedarse sin él hasta que lo reinstales desde una memoria USB. Ten esa memoria a mano. Después de instalarlo, abre el instalador en el menú de la PS3 y reinicia la consola.");

    public static IReadOnlyList<Ps3Program> All =>
    [
        new("webman", Say.In("webMAN MOD (atualização)", "webMAN MOD (update)", "webMAN MOD (actualización)"), Say.In("A peça que recebe os arquivos e instala. Atualize quando houver versão nova.", "The piece that receives the files and installs them. Update it when there is a new version.", "Es lo que recibe los archivos y los instala. Actualízalo cuando haya una versión nueva."),
            "aldostools", "GPL-3.0", "aldostools/webMAN-MOD", @"webMAN_MOD_[\d.]+[a-z]?_Installer\.pkg", Caution: WebManCaution, IsWebMan: true),
        new("ps2-launcher", "PS2 Classics Launcher", Say.In("Necessário para abrir jogos de PS2 (.BIN.ENC) pelo webMAN.", "Needed to open PS2 games (.BIN.ENC) through webMAN.", "Hace falta para abrir juegos de PS2 (.BIN.ENC) con webMAN."),
            "aldostools", "GPL-3.0", "aldostools/webMAN-MOD", @"PS2_Classics_Launcher\.pkg"),
        new("psp-remasters", "PSP Remasters Launcher", Say.In("Necessário para abrir jogos de PSP pelo webMAN.", "Needed to open PSP games through webMAN.", "Hace falta para abrir juegos de PSP con webMAN."),
            "aldostools", "GPL-3.0", "aldostools/webMAN-MOD", @"PSP_Remasters_Launcher\.pkg"),
        new("psp-minis", "PSP Minis Launcher", Say.In("Alternativa para jogos de PSP que não abrem pelo Remasters.", "Alternative for PSP games that do not open with Remasters.", "Alternativa para los juegos de PSP que no se abren con Remasters."),
            "aldostools", "GPL-3.0", "aldostools/webMAN-MOD", @"PSP_Minis_Launcher\.pkg"),
        new("prepiso", "prepISO", Say.In("Faz o PS3 enxergar jogos em HD externo formatado em NTFS ou exFAT.", "Lets the PS3 see games on an external drive formatted as NTFS or exFAT.", "Permite que la PS3 vea juegos en un disco externo con formato NTFS o exFAT."),
            "aldostools", "GPL-3.0", "aldostools/webMAN-MOD", @"prepISO_[\d.]+\.pkg"),
        new("ezremote", "ezRemote Client", Say.In("O PS3 busca arquivos de uma pasta compartilhada do PC (FTP, SMB, WebDAV) e os instala.", "The PS3 fetches files from a shared folder on the PC (FTP, SMB, WebDAV) and installs them.", "La PS3 busca archivos en una carpeta compartida del PC (FTP, SMB, WebDAV) y los instala."),
            "cy33hc", "GPL-3.0", "cy33hc/ps3-ezremote-client", @"ps3-ezremote-client\.pkg"),
        // Só a página: a publicação é antiga e o GitHub não informa a soma do arquivo.
        new("irisman", "IRISMAN", Say.In("Vitrine de jogos com capas e gerenciador de arquivos, no próprio PS3.", "Game browser with covers and a file manager, on the PS3 itself.", "Galería de juegos con carátulas y administrador de archivos, en la propia PS3."),
            "aldostools", "GPL-3.0", "aldostools/IRISMAN", GameFolder: "IRISMAN00"),
        // Só a página: não há publicação de versões no GitHub.
        new("movian", "Movian", Say.In("Tocador de vídeo e música para o PS3.", "Video and music player for the PS3.", "Reproductor de video y música para la PS3."),
            "andoma", "GPL-3.0", "andoma/movian"),
        // Só a página: licença não identificada.
        new("capas", Say.In("Capas e complementos do webMAN", "webMAN covers and add-ons", "Carátulas y complementos de webMAN"), Say.In("Pacotes de capas para a lista de jogos do webMAN.", "Cover packs for webMAN's game list.", "Paquetes de carátulas para la lista de juegos de webMAN."),
            "aldostools", Say.In("não identificada", "not identified", "no identificada"), "aldostools/Resources"),
    ];
}
