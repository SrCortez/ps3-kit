using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace PS3Kit.Core.WebMan;

/// <param name="Modified">Data do item no relógio do PS3; só vem na página real do webMAN.</param>
public sealed record RemoteEntry(string Name, long? SizeBytes, bool IsFolder, DateTime? Modified = null);

/// <summary>O que a página de estado mostra do console agora. Campo nulo = a página não trouxe.</summary>
/// <param name="CpuMaxC">Maior temperatura da CPU desde que o console ligou.</param>
/// <param name="Uptime">Há quanto tempo o console está ligado.</param>
/// <param name="Activity">O que o webMAN diz estar fazendo (ex. "Installing PKG"); nulo quando parado.</param>
public sealed record ConsoleStatus(int? CpuC, int? CpuMaxC, int? RsxC, int? FanPercent, double? FreeGb, TimeSpan? Uptime, string? Activity)
{
    public bool IsInstalling => Activity?.Contains("Install", StringComparison.OrdinalIgnoreCase) == true;
}

/// <param name="Hen">A linha do firmware diz que o console roda HEN (não CFW).</param>
/// <param name="Edition">Edição do webMAN como a página escreve entre colchetes ("Full", "Lite"…); null se não aparece.</param>
public sealed record WebManInfo(string? Version, string? Firmware, double? FreeGb, string? Edition = null, string? ConsoleId = null, string? Activity = null, bool Hen = false)
{
    /// <summary>Edição sabidamente reduzida, em que funções como a instalação por comando podem faltar.</summary>
    /// <summary>O console diz que está instalando um pacote agora (linha "Status" da página).</summary>
    public bool IsInstalling => Activity is not null && Activity.Contains("Installing", StringComparison.OrdinalIgnoreCase);

    public bool IsReducedEdition => Edition is not null
        && (Edition.Equals("Lite", StringComparison.OrdinalIgnoreCase) || Edition.Equals("Standard", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Leitura tolerante das páginas HTML do webMAN MOD (cpursx.ps3 e listagens de pasta).</summary>
public static class PageParser
{
    private static readonly Regex HddRx = new(
        @"HDD:\s*(?:<[^>]+>|&nbsp;|\s)*([\d\.,]+)\s*GB", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex LivresRx = new(
        @"([\d\.,]+)\s*GB\s*(?:Livres|Free)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AnchorRx = new(
        @"<a\s[^>]*?href=""([^""]*)""[^>]*>(.*?)</a>(?:\s*([\d\.,]+)\s*(KB|MB|GB|B)\b)?",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex SizeTextRx = new(
        @"^\s*([\d\.,]+)\s*(KB|MB|GB|B)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex VersionRx = new(
        // "webMAN MOD v1.47", "wMAN MOD 1.47.50" (título da página real) e "webMAN 1.47.50e MOD" (rodapé).
        @"\bw(?:eb)?MAN\s*(?:MOD\s*)?v?(\d+(?:\.\d+)+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Rodapé da página real: "webMAN 1.47.50e MOD - Simple Web Server (NTFS) [Full]".
    private static readonly Regex EditionRx = new(
        @"\bw(?:eb)?MAN\b[^<\[]{0,80}\[([A-Za-z][A-Za-z0-9 \-]{1,20})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex WebManMarkRx = new(@"\bw(?:eb)?MAN\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A página é do webMAN? Roteadores respondem 200 a qualquer caminho, então só o status não basta.</summary>
    public static bool LooksLikeWebMan(string html) => WebManMarkRx.IsMatch(html);

    private static readonly Regex FirmwareRx = new(
        @"(?:Firmware|\bFW)\s*:?\s*(?:<[^>]+>|&nbsp;|\s)*(\d\.\d{2}(?:\s*(?:HEN|CEX|DEX|REBUG|EVILNAT))?)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // A página real escreve "4.93 CEX PS3HEN 3.6.0": o trecho que vira o firmware para no "CEX".
    private static readonly Regex HenRx = new(
        @"(?:Firmware|\bFW)\s*:?\s*(?:<[^>]+>|&nbsp;|\s)*\d\.\d{2}\s*(?:(?:CEX|DEX)\s*)?(?:PS3)?HEN",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Espaço livre em GB. cpursx: '.' decimal e ',' milhar; "GB Livres/Free" da listagem: ',' ou '.' decimal.</summary>
    public static double? FreeGb(string cpursxHtml)
    {
        var m = HddRx.Match(cpursxHtml);
        if (m.Success && TryDouble(m.Groups[1].Value.Replace(",", ""), out var gb)) return gb;

        m = LivresRx.Match(cpursxHtml);
        if (m.Success && TryDouble(m.Groups[1].Value.Replace(',', '.'), out gb)) return gb;

        return null;
    }

    // Página real (webMAN 1.47.50e): uma linha de tabela por item, com o nome no primeiro link (classe "d" = pasta),
    // o tamanho no texto do segundo link e a data na terceira coluna.
    private static readonly Regex RowRx = new(
        @"<tr><td><a\s+class=""([^""]*)""\s+href=""([^""]*)""[^>]*>(.*?)(?=<tr>|</table>|$)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex RealRowMarkRx = new(@"</a>\s*(?:</a>)?\s*<td>\s*<a\s", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RowSizeRx = new(
        @"<td>\s*<a\s[^>]*>\s*([\d\.,]+)\s*(KB|MB|GB|B)\s*</a>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RowDateRx = new(
        @"<td>\s*(\d{1,2}-[A-Za-z]{3}-\d{4} \d{2}:\d{2})", RegexOptions.Compiled);

    public static IReadOnlyList<RemoteEntry> Listing(string folderHtml)
    {
        // Só a página real tem a segunda coluna com o link do tamanho ou de <dir> logo depois do nome.
        if (!RealRowMarkRx.IsMatch(folderHtml)) return AnchorListing(folderHtml);
        return RowListing(RowRx.Matches(folderHtml));
    }

    private static IReadOnlyList<RemoteEntry> RowListing(MatchCollection rows)
    {
        var result = new List<RemoteEntry>();
        foreach (Match m in rows)
        {
            var name = Decode(WebUtility.HtmlDecode(m.Groups[2].Value).TrimEnd('/').Split('/')[^1]);
            if (name.Length == 0 || name == "..") continue;
            var isFolder = m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("d");
            var rest = m.Groups[3].Value;

            long? size = null;
            if (!isFolder && RowSizeRx.Match(rest) is { Success: true } s) size = ToBytes(s.Groups[1].Value, s.Groups[2].Value);

            DateTime? modified = null;
            if (RowDateRx.Match(rest) is { Success: true } d
                && DateTime.TryParseExact(d.Groups[1].Value, "d-MMM-yyyy HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
                modified = when;

            result.Add(new RemoteEntry(name, size, isFolder, modified));
        }
        return result;
    }

    /// <summary>Leitura de reserva, por links soltos, para páginas sem as linhas de tabela.</summary>
    private static IReadOnlyList<RemoteEntry> AnchorListing(string folderHtml)
    {
        var result = new List<RemoteEntry>();
        foreach (Match m in AnchorRx.Matches(folderHtml))
        {
            var href = WebUtility.HtmlDecode(m.Groups[1].Value);
            var text = Regex.Replace(m.Groups[2].Value, "<[^>]+>", "").Trim();
            if (text == "..") continue;

            var isFolder = href.EndsWith('/');
            var name = Decode(href.TrimEnd('/').Split('/')[^1]);
            if (name.Length == 0) continue;

            long? size = null;
            if (!isFolder)
            {
                // PKG de /install.ps3: o texto do link é o tamanho; demais arquivos: tamanho logo depois do link.
                var t = SizeTextRx.Match(text);
                if (t.Success) size = ToBytes(t.Groups[1].Value, t.Groups[2].Value);
                else if (m.Groups[3].Success) size = ToBytes(m.Groups[3].Value, m.Groups[4].Value);
            }
            result.Add(new RemoteEntry(name, size, isFolder));
        }
        return result;
    }

    /// <summary>Os campos de um PARAM.SFO como a página <c>/view.ps3</c> os mostra (tabela "CAMPO | valor").</summary>
    public static IReadOnlyDictionary<string, string> Sfo(string viewHtml)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in SfoRowRx.Matches(viewHtml))
            fields[m.Groups[1].Value] = WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
        return fields;
    }

    /// <summary>
    /// O tamanho exato de um arquivo do console, em bytes; null se a página não disse. A listagem de pasta não serve para isso:
    /// ela arredonda para KB ou MB (visto no console real: 1.719.136 bytes aparecem como "1,678 KB").
    /// </summary>
    public static async Task<long?> ExactSizeAsync(IWebMan web, string remotePath, CancellationToken ct)
    {
        try { return StatBytes(await web.GetAsync("/stat.ps3" + string.Join('/', remotePath.Split('/').Select(Uri.EscapeDataString)), ct)); }
        catch (WebManUnreachableException) { return null; }
    }

    /// <summary>O tamanho total que a página <c>/stat.ps3</c> informa para uma pasta ou arquivo; null se não aparece.</summary>
    public static long? StatBytes(string statHtml)
    {
        var m = StatBytesRx.Match(statHtml);
        return m.Success && long.TryParse(m.Groups[1].Value.Replace(",", "").Replace(".", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var b) ? b : null;
    }

    private static readonly Regex SfoRowRx = new(@"<tr><td[^>]*>([A-Z0-9_]{2,32})<td>([^<]*)", RegexOptions.Compiled);
    private static readonly Regex StatBytesRx = new(@"\(([\d.,]+)\s*bytes\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>O estado do console na página <c>cpursx</c>. Cada campo é lido por conta própria: o que não aparece fica nulo.</summary>
    public static ConsoleStatus Status(string cpursxHtml)
    {
        var text = WebUtility.HtmlDecode(Regex.Replace(cpursxHtml, "<[^>]+>", " "));
        var cpu = CpuRx.Match(text);
        var rsx = RsxRx.Match(text);
        var fan = FanRx.Match(text);
        var activity = ActivityRx.Match(cpursxHtml);
        var up = UptimeRx.Match(cpursxHtml);
        return new ConsoleStatus(
            cpu.Success ? int.Parse(cpu.Groups[1].Value, CultureInfo.InvariantCulture) : null,
            cpu.Groups[2].Success ? int.Parse(cpu.Groups[2].Value, CultureInfo.InvariantCulture) : null,
            rsx.Success ? int.Parse(rsx.Groups[1].Value, CultureInfo.InvariantCulture) : null,
            fan.Success ? int.Parse(fan.Groups[1].Value, CultureInfo.InvariantCulture) : null,
            FreeGb(cpursxHtml),
            up.Success ? Uptime(up.Groups[1].Value) : null,
            activity.Success && activity.Groups[1].Value.Trim() is { Length: > 0 } a ? WebUtility.HtmlDecode(a) : null);
    }

    /// <summary>"horas:min:seg", com as horas passando de 24; o leitor do .NET tomaria "30:00:00" por trinta dias.</summary>
    private static TimeSpan Uptime(string text)
    {
        var p = text.Split(':').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();
        return new TimeSpan(p[0], p[1], p[2]);
    }

    // "CPU: 54°C (MAX: 68°C)" e "RSX: 59°C"; a linha em °F vem depois e não casa (exige C). O sinal de grau é
    // opcional: conforme a codificação em que a página foi lida ele chega como outro caractere.
    private static readonly Regex CpuRx = new(@"CPU:\s*(\d{1,3})\s*[^\dF]?\s*C(?:\s*\(MAX:\s*(\d{1,3})\s*[^\dF]?\s*C\))?", RegexOptions.Compiled);
    private static readonly Regex RsxRx = new(@"RSX:\s*(\d{1,3})\s*[^\dF]?\s*C", RegexOptions.Compiled);
    // O rótulo da ventoinha muda com o idioma; o formato "29% (0x4C)" não.
    private static readonly Regex FanRx = new(@"(\d{1,3})\s*%\s*\(0x[0-9A-Fa-f]{1,2}\)", RegexOptions.Compiled);
    private static readonly Regex ActivityRx = new(@"Status:\s*([^<]{1,80})<", RegexOptions.Compiled);
    private static readonly Regex UptimeRx = new(@"title=""Startup"">.*?</label>\s*(\d{1,3}:\d{2}:\d{2})", RegexOptions.Compiled | RegexOptions.Singleline);

    public static WebManInfo Info(string cpursxHtml)
    {
        var v = VersionRx.Match(cpursxHtml);
        var f = FirmwareRx.Match(cpursxHtml);
        return new WebManInfo(
            v.Success ? v.Groups[1].Value : null,
            f.Success ? f.Groups[1].Value.Trim() : null,
            FreeGb(cpursxHtml),
            EditionRx.Match(cpursxHtml) is { Success: true } e ? e.Groups[1].Value.Trim() : null,
            ConsoleId(cpursxHtml),
            ActivityRx.Match(cpursxHtml) is { Success: true } a && a.Groups[1].Value.Trim().Length > 0 ? WebUtility.HtmlDecode(a.Groups[1].Value.Trim()) : null,
            HenRx.IsMatch(cpursxHtml));
    }

    private static readonly Regex MacRx = new(@"MAC\s*Addr\s*:\s*(?:<[^>]*>\s*)*((?:[0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2})", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Um nome curto e estável para este console, tirado do endereço da placa de rede que a página mostra, embaralhado para
    /// que o endereço em si não fique guardado em arquivo nenhum. Serve só para o programa não confundir dois consoles
    /// (o registro do que foi enviado e a fila guardada são de um console só). Null se a página não mostra o endereço.
    /// </summary>
    public static string? ConsoleId(string cpursxHtml)
    {
        var m = MacRx.Match(cpursxHtml);
        if (!m.Success) return null;
        var mac = m.Groups[1].Value.ToUpperInvariant();
        if (mac == "00:00:00:00:00:00") return null;
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes("ps3kit-console:" + mac));
        return Convert.ToHexStringLower(hash)[..12];
    }

    private static string Decode(string s) => Uri.UnescapeDataString(s.Replace('+', ' '));

    private static bool TryDouble(string s, out double d) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d);

    private static long? ToBytes(string number, string unit)
    {
        if (!TryDouble(NormalizeListingNumber(number), out var n)) return null;
        double mult = unit.ToUpperInvariant() switch
        {
            "GB" => 1024d * 1024 * 1024,
            "MB" => 1024d * 1024,
            "KB" => 1024d,
            _ => 1d,
        };
        return (long)Math.Round(n * mult);
    }

    /// <summary>"8,192" (milhar) vs "230,5" (decimal); com '.' e ',' juntos vale o último como decimal.</summary>
    private static string NormalizeListingNumber(string s)
    {
        var comma = s.LastIndexOf(',');
        var dot = s.LastIndexOf('.');
        if (comma >= 0 && dot >= 0)
            return comma > dot ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        if (comma >= 0)
            return Regex.IsMatch(s, @"^\d{1,3}(,\d{3})+$") ? s.Replace(",", "") : s.Replace(',', '.');
        return s;
    }
}