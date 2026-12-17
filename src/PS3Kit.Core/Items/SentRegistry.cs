using System.Text.Json;

namespace PS3Kit.Core.Items;

/// <summary>Registro local do que o programa enviou ao PS3 (caminho remoto -> tamanho). Comparação sensível a maiúsculas.</summary>
public sealed class SentRegistry
{
    private readonly string _jsonPath;
    private readonly object _lock = new();
    private readonly Dictionary<string, long> _items;

    // De qual arquivo do computador veio cada envio (ver SourceStamp). Fica num arquivo ao lado, para o registro principal
    // continuar legível pelas versões anteriores do programa.
    private readonly string _stampsPath;
    private readonly Dictionary<string, string> _stamps;

    public SentRegistry(string jsonPath)
    {
        _jsonPath = jsonPath;
        _items = Load<long>(jsonPath, out _unreadable);
        _stampsPath = Path.ChangeExtension(jsonPath, ".origem.json");
        _stamps = Load<string>(_stampsPath, out _stampsUnreadable);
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

    /// <param name="stamp">De qual arquivo do computador ele veio (<see cref="SourceStamp"/>); null = não se sabe.</param>
    public void Add(string remotePath, long size, string? stamp = null)
    {
        lock (_lock)
        {
            _items[_scope + remotePath] = size;
            if (stamp is null) _stamps.Remove(_scope + remotePath);
            else _stamps[_scope + remotePath] = stamp;
            Save();
        }
    }

    public void Remove(string remotePath)
    {
        lock (_lock)
        {
            var had = _items.Remove(_scope + remotePath);
            if (_stamps.Remove(_scope + remotePath) || had) Save();
        }
    }

    /// <summary>O arquivo mudou de nome ou de pasta no PS3: o que se sabe dele vai junto. O que não é nosso continua não sendo.</summary>
    public void Rename(string from, string to)
    {
        lock (_lock)
        {
            if (!_items.Remove(_scope + from, out var size)) return;
            _items[_scope + to] = size;
            if (_stamps.Remove(_scope + from, out var stamp)) _stamps[_scope + to] = stamp;
            else _stamps.Remove(_scope + to);
            Save();
        }
    }

    /// <summary>
    /// O que enviamos para <paramref name="remotePath"/> veio deste mesmo arquivo (ou pasta) do computador? Só então dá para
    /// continuar um envio pela metade ou dar o arquivo por já enviado. Envio de versão anterior do programa, sem a origem
    /// anotada, é julgado pelo tamanho que o arquivo tinha ao ser enviado.
    /// </summary>
    public bool CameFrom(string remotePath, string localPath)
    {
        string? stamp;
        long size;
        lock (_lock)
        {
            if (!_items.TryGetValue(_scope + remotePath, out size)) return false;
            _stamps.TryGetValue(_scope + remotePath, out stamp);
        }
        var now = SourceStamp.Of(localPath);
        return stamp is not null ? stamp == now : now.StartsWith(size + ":", StringComparison.Ordinal);
    }

    /// <summary>A última gravação falhou (disco cheio, sem acesso): o registro vale nesta abertura, mas não na próxima.</summary>
    public bool SaveFailed { get; private set; }

    public bool IsOurs(string remotePath)
    {
        lock (_lock) return _items.ContainsKey(_scope + remotePath);
    }

    // O arquivo existe mas não pôde ser lido (em uso, sem acesso). Gravar por cima apagaria o registro de tudo o que já
    // foi enviado, então nesta abertura o registro vale só na memória e o arquivo fica como está.
    private readonly bool _unreadable;
    private readonly bool _stampsUnreadable;

    private static Dictionary<string, T> Load<T>(string path, out bool unreadable)
    {
        unreadable = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    var d = JsonSerializer.Deserialize<Dictionary<string, T>>(File.ReadAllText(path));
                    if (d != null) return new Dictionary<string, T>(d, StringComparer.Ordinal);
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
        return new Dictionary<string, T>(StringComparer.Ordinal);
    }

    private void Save()
    {
        // Não poder gravar o registro não pode derrubar um envio que está dando certo.
        try
        {
            if (!_stampsUnreadable) Write(_stampsPath, _stamps);
            if (!_unreadable) Write(_jsonPath, _items);
            SaveFailed = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SaveFailed = true; }
    }

    private static void Write<T>(string path, Dictionary<string, T> data)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(data));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
