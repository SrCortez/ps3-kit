using System.Text.Json;
using System.Text.Json.Serialization;
using PS3Kit.Core.Items;

namespace PS3Kit.Core.Queue;

/// <summary>Em que ponto uma parte estava quando o diário foi gravado pela última vez.</summary>
public enum JournalPhase { Waiting, Sending, Sent, InstallRequested, Done, Unconfirmed, Failed, Skipped }

/// <summary>Uma parte da fila no diário: o item, a fase e o nome que o arquivo recebeu no PS3 (quando já foi escolhido).</summary>
public sealed record JournalEntry(string LocalPath, ItemKind Kind, string GameKey, string Title, int Part, long SizeBytes, string RemoteDir,
    JournalPhase Phase, string? RemoteName)
{
    public QueueItem ToItem() => new(LocalPath, Kind, GameKey, Title, Part, SizeBytes, RemoteDir);

    /// <summary>A parte já teve um resultado: não é refeita ao retomar.</summary>
    [JsonIgnore]
    public bool IsFinal => Phase is JournalPhase.Done or JournalPhase.Unconfirmed or JournalPhase.Failed or JournalPhase.Skipped;
}

/// <summary>
/// Diário da fila em disco (<c>fila.json</c>): o que estava sendo feito, para o programa poder continuar depois de fechado
/// ou derrubado. Gravado por troca de arquivo, então nunca fica pela metade. Ler ou gravar nunca lança: diário ausente,
/// ilegível ou de outra versão vale como "não há fila guardada", e um disco que recusa a gravação não para a fila.
/// </summary>
public sealed class QueueJournal(string jsonPath)
{
    private const int CurrentVersion = 1;

    private sealed record Data(int Version, List<JournalEntry> Entries, string? ConsoleId = null);

    private string? _console;
    private string? _savedConsole;

    /// <summary>O console para o qual as próximas gravações valem (ver <see cref="PS3Kit.Core.WebMan.PageParser.ConsoleId"/>).</summary>
    public void UseConsole(string? consoleId)
    {
        lock (_lock) _console = consoleId;
    }

    /// <summary>O console da fila que está guardada; null se o arquivo não diz (fila de versão anterior) ou não há fila.</summary>
    public string? SavedConsoleId
    {
        get { lock (_lock) { _entries ??= Read(); return _savedConsole; } }
    }

    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly object _lock = new();
    private List<JournalEntry>? _entries;

    /// <summary>Começa o diário de uma fila nova: todas as partes "na fila".</summary>
    public void Begin(IEnumerable<QueueItem> items) => Begin(items.Select(i => (i, JournalPhase.Waiting, (string?)null)));

    /// <summary>Começa o diário de uma fila retomada, com a fase e o nome remoto que cada parte já tinha.</summary>
    public void Begin(IEnumerable<(QueueItem Item, JournalPhase Phase, string? RemoteName)> items)
    {
        lock (_lock)
        {
            _entries = items.Select(x => new JournalEntry(x.Item.LocalPath, x.Item.Kind, x.Item.GameKey, x.Item.Title, x.Item.Part,
                x.Item.SizeBytes, x.Item.RemoteDir, x.Phase, x.RemoteName)).ToList();
            Save();
        }
    }

    /// <summary>Anota a fase nova de uma parte. <paramref name="remoteName"/> nulo mantém o nome já anotado.</summary>
    public void Set(QueueItem item, JournalPhase phase, string? remoteName = null)
    {
        lock (_lock)
        {
            _entries ??= Read();
            var i = _entries.FindIndex(e => string.Equals(e.LocalPath, item.LocalPath, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return;
            _entries[i] = _entries[i] with { Phase = phase, RemoteName = remoteName ?? _entries[i].RemoteName };
            Save();
        }
    }

    /// <summary>O que está guardado; vazio se não há diário.</summary>
    public IReadOnlyList<JournalEntry> Load()
    {
        lock (_lock) return (_entries ??= Read()).ToList();
    }

    /// <summary>Há pelo menos uma parte sem resultado.</summary>
    public bool HasUnfinished => Load().Any(e => !e.IsFinal);

    /// <summary>A fila terminou ou foi abandonada: o diário some.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _entries = [];
            try { File.Delete(jsonPath); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private List<JournalEntry> Read()
    {
        try
        {
            if (!File.Exists(jsonPath)) return [];
            var data = JsonSerializer.Deserialize<Data>(File.ReadAllText(jsonPath), Options);
            if (data is not { Version: CurrentVersion, Entries: not null }) return [];
            _savedConsole = data.ConsoleId;
            // Linha sem caminho ou sem pasta de destino não serve para retomar nada.
            return data.Entries.Where(e => !string.IsNullOrWhiteSpace(e?.LocalPath) && !string.IsNullOrWhiteSpace(e.RemoteDir)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return [];
        }
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(jsonPath))!;
            Directory.CreateDirectory(dir);
            var tmp = Path.Combine(dir, Path.GetFileName(jsonPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Data(CurrentVersion, _entries!, _console), Options));
            _savedConsole = _console;
            File.Move(tmp, jsonPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // O diário é uma ajuda para depois; não poder gravá-lo não pode parar o envio.
        }
    }
}
