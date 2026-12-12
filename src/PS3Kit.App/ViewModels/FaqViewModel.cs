using System.Text;

namespace PS3Kit.App.ViewModels;

public enum FaqBlockKind { Heading, Question, Text }

/// <summary>One paragraph of the FAQ page.</summary>
public sealed record FaqBlock(FaqBlockKind Kind, string Text)
{
    public bool IsHeading => Kind == FaqBlockKind.Heading;
    public bool IsQuestion => Kind == FaqBlockKind.Question;
}

/// <summary>
/// The "Dúvidas frequentes" page: <c>docs/duvidas-frequentes.md</c> (the one source, also used by the site), read from inside the
/// program and shown as plain paragraphs. Only the little Markdown the file uses is understood: "#" titles, "**pergunta**" lines and text.
/// </summary>
public sealed class FaqViewModel(string markdown)
{
    private const string Resource = "PS3Kit.App.duvidas-frequentes.md";

    public IReadOnlyList<FaqBlock> Blocks { get; } = Parse(markdown);

    public static string ReadEmbedded()
    {
        using var stream = typeof(FaqViewModel).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"Embedded resource {Resource} is missing.");
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    internal static IReadOnlyList<FaqBlock> Parse(string markdown)
    {
        var blocks = new List<FaqBlock>();
        var paragraph = new StringBuilder();
        var firstTitle = true;

        void Flush()
        {
            if (paragraph.Length > 0) blocks.Add(new FaqBlock(FaqBlockKind.Text, paragraph.ToString()));
            paragraph.Clear();
        }

        var inComment = false;
        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            // Notes for whoever edits the file go in HTML comments, which neither the program nor the site shows.
            if (inComment) { inComment = !line.Contains("-->", StringComparison.Ordinal); continue; }
            if (line.StartsWith("<!--", StringComparison.Ordinal)) { inComment = !line.Contains("-->", StringComparison.Ordinal); continue; }
            if (line.Length == 0) { Flush(); continue; }
            if (line.StartsWith('#'))
            {
                Flush();
                // The page title is the window's own: the "# Dúvidas…" line is not repeated.
                if (line.StartsWith("# ", StringComparison.Ordinal) && firstTitle) { firstTitle = false; continue; }
                blocks.Add(new FaqBlock(FaqBlockKind.Heading, line.TrimStart('#').Trim()));
                continue;
            }
            if (line.StartsWith("**", StringComparison.Ordinal) && line.EndsWith("**", StringComparison.Ordinal) && line.Length > 4)
            {
                Flush();
                blocks.Add(new FaqBlock(FaqBlockKind.Question, Plain(line[2..^2])));
                continue;
            }
            if (paragraph.Length > 0) paragraph.Append(' ');
            paragraph.Append(Plain(line));
        }
        Flush();
        return blocks;
    }

    /// <summary>The page is plain text: the marks of bold and of code are dropped.</summary>
    private static string Plain(string line) => line.Replace("**", "", StringComparison.Ordinal).Replace("`", "", StringComparison.Ordinal);
}
