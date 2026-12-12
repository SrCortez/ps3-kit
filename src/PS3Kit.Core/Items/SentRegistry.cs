using System.Text.Json;

namespace PS3Kit.Core.Items;

/// <summary>Registro local do que o programa enviou ao PS3 (caminho remoto -> tamanho). Comparação sensível a maiúsculas.</summary>
public sealed class SentRegistry
{
    private readonly string _jsonPath;
    private readonly object _lock = new();
    private readonly Dictionary<string, long> _items;

    public SentRegistry(string jsonPath)
    {
        _jsonPath = jsonPath;
        _items = Load(jsonPath, out _unreadable);
    }

    private string _scope = "";

    /// <summary>
    /// Daqui em diante o registro fala deste console: o que foi enviado a outro não conta como "nosso" aqui (o mesmo caminho
    /// existe em todo PS3, e é esse registro que autoriza apagar). Null = console sem identificação: vale o registro antigo,
    /// sem dono. Na primeira vez que um console identificado aparece, as linhas antigas sem dono passam a ser dele: foram
    /// enviadas quando o programa só conhecia um console.
    /// </summary>
    public void Use(string? consoleId)
    {
        lock (_lock)
        {
            _scope = consoleId is { Length: > 0 } ? consoleId + "|" : "";
            if (_scope.Length == 0) return;
            var legacy = _items.Keys.Where(k => k.StartsWith('/')).ToList();
            if (legacy.Count == 0 || _items.Keys.Any(k => !k.StartsWith('/'))) return;
            foreach (var path in legacy)
            {
                _items[_scope + path] = _items[path];
                _items.Remove(path);
            }
            Save();
        }
    }

    public void Add(string remotePath, long size)
    {
        lock (_lock) { _items[_scope + remotePath] = size; Save(); }
    }

    public void Remove(string remotePath)
    {
        lock (_lock) { if (_items.Remove(_scope + remotePath)) Save(); }
    }

    public bool IsOurs(string remotePath)
    {
        lock (_lock) return _items.ContainsKey(_scope + remotePath);
    }

    // O arquivo existe mas não pôde ser lido (em uso, sem acesso). Gravar por cima apagaria o registro de tudo o que já
    // foi enviado, então nesta abertura o registro vale só na memória e o arquivo fica como está.
    private readonly bool _unreadable;

    private static Dictionary<string, long> Load(string path, out bool unreadable)
    {
        unreadable = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    var d = JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(path));
                    if (d != null) return new Dictionary<string, long>(d, StringComparer.Ordinal);
                }
                break;
            }
            catch (JsonException) { break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt < 3) { Thread.Sleep(80); continue; }
                unreadable = true;
                break;
            }
        }
        return new Dictionary<string, long>(StringComparer.Ordinal);
    }

    private void Save()
    {
        if (_unreadable) return;
        var dir = Path.GetDirectoryName(Path.GetFullPath(_jsonPath))!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, Path.GetFileName(_jsonPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(tmp, JsonSerializer.Serialize(_items));
        File.Move(tmp, _jsonPath, overwrite: true);
    }
}
