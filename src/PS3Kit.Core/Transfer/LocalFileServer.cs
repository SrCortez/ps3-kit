using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace PS3Kit.Core.Transfer;

/// <summary>
/// Serve por HTTP exatamente um arquivo, num caminho com token aleatório (/{token}/{nome}); qualquer outro caminho dá 404.
/// Aceita Range (o webMAN pode retomar). Reutilizável: cada <see cref="Serve"/> troca o arquivo e o token.
/// Não mexe no firewall e liga só no IP local escolhido (nunca em todas as interfaces); o Windows mostra o aviso uma vez.
/// </summary>
public sealed class LocalFileServer : IDisposable
{
    public const int DefaultPort = 8765;

    private readonly IPAddress _localIp;
    private readonly int _port;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private string? _file;
    private string? _path;
    private int _hits;

    /// <summary>Quantas requisições ao arquivo atual foram atendidas (prova de que o PS3 realmente puxou).</summary>
    public int Hits => Volatile.Read(ref _hits);

    /// <summary>Prefixos em que o servidor escuta agora (para teste).</summary>
    internal IReadOnlyList<string> ListeningPrefixes => _listener is null ? [] : [$"http://{((IPEndPoint)_listener.LocalEndpoint).Address}:{_port}/"];

    public LocalFileServer(IPAddress localIp, int port = DefaultPort)
    {
        _localIp = localIp;
        _port = port;
    }

    /// <summary>Endereço do PC na mesma sub-rede do PS3 (a interface que o sistema usaria para chegar nele). Não envia pacotes.</summary>
    public static IPAddress LocalIpFor(IPAddress ps3)
    {
        using var s = new Socket(ps3.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        s.Connect(ps3, 9);
        return ((IPEndPoint)s.LocalEndPoint!).Address;
    }

    /// <summary>
    /// Começa a servir <paramref name="filePath"/> e devolve a URL que o PS3 deve baixar. O último trecho da URL é
    /// <paramref name="servedName"/> (o nome com que o webMAN grava; padrão: o nome do arquivo local).
    /// </summary>
    public Uri Serve(string filePath, string? servedName = null)
    {
        Stop();
        _file = filePath;
        Interlocked.Exchange(ref _hits, 0);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        _path = "/" + token + "/" + Uri.EscapeDataString(servedName ?? Path.GetFileName(filePath));

        _listener = Listen();
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_listener, _cts.Token));
        return new Uri($"http://{_localIp}:{_port}{_path}");
    }

    // TcpListener, não HttpListener: o HttpListener do Windows (http.sys) recusa com "Acesso negado" quem não é
    // administrador ao escutar num IP da rede. Visto no PS3 real: o modo "o PS3 puxa" falhava logo ao começar.
    private TcpListener Listen()
    {
        var l = new TcpListener(_localIp, _port);
        try { l.Start(); return l; }
        catch (SocketException e)
        {
            throw new LocalPortException(_port, e);
        }
    }

    private async Task LoopAsync(TcpListener l, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await l.AcceptTcpClientAsync(ct); }
            catch { return; } // listener fechado
            _ = Task.Run(() => HandleAsync(client, ct), ct);
        }
    }

    /// <summary>Uma requisição por conexão (resposta com Connection: close); basta para o download do webMAN.</summary>
    private async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        try
        {
            using var _ = client;
            client.NoDelay = true;
            var net = client.GetStream();
            var head = await ReadHeadAsync(net, ct);
            if (head is null) return;
            var lines = head.Split("\r\n");
            var first = lines[0].Split(' ');
            var method = first.Length >= 2 ? first[0] : "";
            var target = first.Length >= 2 ? first[1] : "";
            string? range = null;
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon > 0 && line[..colon].Trim().Equals("Range", StringComparison.OrdinalIgnoreCase)) range = line[(colon + 1)..].Trim();
            }

            if (target != _path || (method != "GET" && method != "HEAD"))
            {
                await WriteHeadAsync(net, "404 Not Found", 0, null, ct);
                return;
            }

            Interlocked.Increment(ref _hits);
            await using var file = new FileStream(_file!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, true);
            var total = file.Length;
            long start = 0, end = total - 1;
            var status = "200 OK";
            string? contentRange = null;

            if (range is not null && TryParseRange(range, total, out start, out end))
            {
                status = "206 Partial Content";
                contentRange = $"bytes {start}-{end}/{total}";
            }
            else if (range is not null)
            {
                await WriteHeadAsync(net, "416 Range Not Satisfiable", 0, $"bytes */{total}", ct);
                return;
            }

            var length = end - start + 1;
            await WriteHeadAsync(net, status, length, contentRange, ct);
            if (method == "HEAD") return;

            file.Seek(start, SeekOrigin.Begin);
            var buf = new byte[81920];
            while (length > 0)
            {
                var n = await file.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, length)), ct);
                if (n == 0) break;
                await net.WriteAsync(buf.AsMemory(0, n), ct);
                length -= n;
            }
            await net.FlushAsync(ct);
        }
        catch { /* cliente desconectou ou servidor parou: o PS3 retoma com Range */ }
    }

    /// <summary>Lê até a linha em branco que fecha o cabeçalho; null se a conexão fechou antes ou o cabeçalho passou de 16 KB.</summary>
    private static async Task<string?> ReadHeadAsync(NetworkStream net, CancellationToken ct)
    {
        var buf = new byte[16384];
        var len = 0;
        while (len < buf.Length)
        {
            var n = await net.ReadAsync(buf.AsMemory(len, buf.Length - len), ct);
            if (n == 0) return null;
            len += n;
            var text = System.Text.Encoding.ASCII.GetString(buf, 0, len);
            var endAt = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (endAt >= 0) return text[..endAt];
        }
        return null;
    }

    private static Task WriteHeadAsync(NetworkStream net, string status, long length, string? contentRange, CancellationToken ct)
    {
        var head = $"HTTP/1.1 {status}\r\nContent-Type: application/octet-stream\r\nAccept-Ranges: bytes\r\nContent-Length: {length}\r\n"
                   + (contentRange is null ? "" : $"Content-Range: {contentRange}\r\n") + "Connection: close\r\n\r\n";
        return net.WriteAsync(System.Text.Encoding.ASCII.GetBytes(head), ct).AsTask();
    }

    private static bool TryParseRange(string header, long total, out long start, out long end)
    {
        start = 0; end = total - 1;
        if (!header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || header.Contains(',')) return false;
        var parts = header[6..].Split('-', 2);
        if (parts.Length != 2) return false;
        if (parts[0].Length == 0)
        {
            if (!long.TryParse(parts[1], out var suffix) || suffix <= 0) return false;
            start = Math.Max(0, total - suffix);
        }
        else
        {
            if (!long.TryParse(parts[0], out start)) return false;
            if (parts[1].Length > 0 && !long.TryParse(parts[1], out end)) return false;
            end = Math.Min(end, total - 1);
        }
        return start >= 0 && start <= end;
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
        _listener = null;
        _cts = null;
        _loop = null;
    }

    public void Dispose() => Stop();
}
