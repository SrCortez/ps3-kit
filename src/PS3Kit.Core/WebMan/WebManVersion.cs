using System.Globalization;
using System.Text.RegularExpressions;

namespace PS3Kit.Core.WebMan;

/// <summary>Versão do webMAN MOD no formato do autor: números com pontos e, às vezes, uma letra de revisão ("1.47.50g").</summary>
public sealed record WebManVersion(IReadOnlyList<int> Numbers, char? Revision) : IComparable<WebManVersion>
{
    private static readonly Regex Rx = new(@"(\d+(?:\.\d+){1,3})([a-z])?(?![\w.])", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Acha a primeira versão no texto ("webMAN MOD 1.47.50g" → 1.47.50g); null se não há.</summary>
    public static WebManVersion? Find(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Rx.Match(text);
        if (!m.Success) return null;
        var numbers = m.Groups[1].Value.Split('.').Select(n => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : int.MaxValue).ToList();
        return new WebManVersion(numbers, m.Groups[2].Success ? char.ToLowerInvariant(m.Groups[2].Value[0]) : null);
    }

    public int CompareTo(WebManVersion? other)
    {
        if (other is null) return 1;
        for (var i = 0; i < Math.Max(Numbers.Count, other.Numbers.Count); i++)
        {
            var c = (i < Numbers.Count ? Numbers[i] : 0).CompareTo(i < other.Numbers.Count ? other.Numbers[i] : 0);
            if (c != 0) return c;
        }
        return (Revision ?? (char)0).CompareTo(other.Revision ?? (char)0);   // sem letra vem antes de "a"
    }

    public override string ToString() => string.Join('.', Numbers) + Revision;
}
