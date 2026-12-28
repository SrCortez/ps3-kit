using System.Net;
using FluentFTP;
using FluentFTP.Exceptions;

namespace PS3Kit.Core.Transfer;

/// <summary>Adaptador fino de <see cref="IFtpOps"/> sobre o FluentFTP (modo passivo; anônimo por padrão).</summary>
public sealed class FluentFtpOps : IFtpOps, PS3Kit.Core.Saves.ISaveFiles, PS3Kit.Core.Library.IRemoteRename, IAsyncDisposable
{
    private readonly AsyncFtpClient _client;

    public FluentFtpOps(string host, int port = 21, string? user = null, string? password = null, IPAddress? localIp = null)
    {
        var credential = user is null ? new NetworkCredential("anonymous", "anonymous@") : new NetworkCredential(user, password ?? "");
        _client = new AsyncFtpClient(host, credential, port);
        _client.Config.DataConnectionType = FtpDataConnectionType.PASV;
        if (localIp is not null) _client.Config.SocketLocalIp = localIp;   // a placa que a pessoa escolheu
        _client.Config.ConnectTimeout = 10_000;
        _client.Config.DataConnectionConnectTimeout = 10_000;
        _client.Config.DataConnectionReadTimeout = 30_000;
    }

    public Task<long?> SizeAsync(string path) => Run(async () =>
    {
        var size = await _client.GetFileSize(path, -1);
        return size < 0 ? (long?)null : size;
    });

    public Task<bool> ExistsAsync(string path) => Run(() => _client.FileExists(path));

    public Task<bool> DirExistsAsync(string dir) => Run(() => _client.DirectoryExists(dir.TrimEnd('/')));

    public Task EnsureDirAsync(string dir) => Run(async () =>
    {
        var path = dir.TrimEnd('/');
        if (path.Length > 0 && !await _client.DirectoryExists(path)) await _client.CreateDirectory(path);
        return true;
    });

    public Task AppendFromAsync(Stream s, string path, long offset) => Run(async () =>
    {
        await using (var remote = await _client.OpenAppend(path))
        {
            await s.CopyToAsync(remote);
        }
        await _client.GetReply();
        return true;
    });

    public Task DownloadAsync(string remotePath, Stream to, CancellationToken ct) => Run(async () =>
    {
        if (!await _client.DownloadStream(to, remotePath, token: ct)) throw new IOException(Say.In("o PS3 não entregou o arquivo ", "the PS3 did not deliver the file ", "la PS3 no entregó el archivo ") + remotePath);
        return true;
    });

    /// <summary>Grava por cima do que houver no caminho.</summary>
    public Task UploadAsync(Stream from, string remotePath, CancellationToken ct) => Run(async () =>
    {
        var status = await _client.UploadStream(from, remotePath, FtpRemoteExists.Overwrite, createRemoteDir: false, token: ct);
        if (status == FtpStatus.Failed) throw new IOException(Say.In("o PS3 não aceitou o arquivo ", "the PS3 did not accept the file ", "la PS3 no aceptó el archivo ") + remotePath);
        return true;
    });

    /// <summary>Troca de nome ou de pasta no mesmo disco. Sem teste automático: só com o console.</summary>
    public Task RenameAsync(string from, string to) => Run(async () =>
    {
        try { await _client.Rename(from, to); }
        catch (FtpCommandException e) { throw new IOException(Say.In("o PS3 não aceitou trocar o nome de ", "the PS3 did not accept renaming ", "la PS3 no aceptó cambiar el nombre de ") + from, e); }
        return true;
    });

    public Task DeleteAsync(string path) => Run(async () =>
    {
        try { await _client.DeleteFile(path); }
        catch (FtpCommandException e) { throw new IOException(Say.In("o PS3 não aceitou apagar ", "the PS3 did not accept deleting ", "la PS3 no aceptó borrar ") + path, e); }
        return true;
    });

    public async ValueTask DisposeAsync() => await _client.DisposeAsync();

    /// <summary>Conecta se preciso e converte falhas de rede/FTP em IOException, que o envio sabe retentar.</summary>
    private async Task<T> Run<T>(Func<Task<T>> op)
    {
        try
        {
            if (!_client.IsConnected) await _client.Connect();
            return await op();
        }
        catch (FtpAuthenticationException e)
        {
            // Não é IOException de propósito: o envio retenta IOException, e senha errada não melhora com o tempo.
            throw new FtpLoginException(e);
        }
        catch (LocalFileException)
        {
            // O envio parou no meio por causa do arquivo daqui: a conexão ficou com uma resposta pendente e não serve mais.
            try { await _client.Disconnect(); } catch { /* conexão já morta */ }
            throw;
        }
        // IOException também: a conexão que o PS3 encerrou por ficar parada aparece assim, e sem o Disconnect o cliente
        // continuaria se dizendo conectado e falharia de novo na próxima chamada.
        catch (Exception e) when (e is FtpException or TimeoutException or System.Net.Sockets.SocketException or IOException)
        {
            try { await _client.Disconnect(); } catch { /* conexão já morta */ }
            throw new IOException(Say.In("Falha FTP: ", "FTP failure: ", "Error de FTP: ") + e.Message, e);
        }
    }
}
