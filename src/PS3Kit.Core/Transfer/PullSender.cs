using System.Diagnostics;

namespace PS3Kit.Core.Transfer;

/// <summary>
/// "O PS3 puxa": o PC serve o arquivo por HTTP e pede ao webMAN (/download.ps3) que o baixe.
/// O progresso vem do tamanho do arquivo remoto (FTP SIZE) a cada <c>pollInterval</c>; termina quando ele iguala o local.
/// Visto no console: o PS3 baixa primeiro para <see cref="TempDir"/> e só no fim move para o destino; enquanto o destino
/// está vazio, o tamanho que vale para o progresso (e para saber que não parou) é o do arquivo temporário. Com arquivo
/// grande (visto com 2 GB) o webMAN desiste de esperar e não move: o arquivo fica inteiro na pasta temporária. Aí quem
/// move é este envio, por FTP, depois de alguns ciclos com o temporário completo e o destino vazio.
/// O nome remoto segue a mesma regra do <see cref="FtpSender"/> (<see cref="RemoteNames"/>); um arquivo nosso completo não é baixado de novo.
/// Um parcial nosso não pode ser retomado por aqui: é apagado (só porque é nosso) e baixado de novo com o mesmo nome.
/// </summary>
public sealed class PullSender : ISender
{
    /// <summary>Onde o baixador do PS3 guarda o arquivo enquanto baixa.</summary>
    public const string TempDir = "/dev_hdd0/tmp/downloader/";

    /// <summary>Ciclos com o temporário completo e o destino vazio antes de este envio mover o arquivo.</summary>
    public const int PollsBeforeMoving = 3;

    private readonly WebMan.IWebMan _web;
    private readonly IFtpOps _sizeSource;
    private readonly LocalFileServer _server;
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _stallTimeout;
    private readonly Func<string, bool> _isOurs;
    private readonly Func<string, string, bool>? _cameFrom;

    /// <param name="isOurs">Diz se um caminho remoto foi criado por este app (registro de envios).</param>
    public PullSender(WebMan.IWebMan web, IFtpOps sizeSource, LocalFileServer server, Func<string, bool> isOurs,
        TimeSpan? pollInterval = null, TimeSpan? stallTimeout = null, Func<string, string, bool>? cameFrom = null)
    {
        _cameFrom = cameFrom;
        _isOurs = isOurs;
        _web = web;
        _sizeSource = sizeSource;
        _server = server;
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(5);
        _stallTimeout = stallTimeout ?? TimeSpan.FromMinutes(2);
    }

    public async Task<string> SendAsync(string localPath, string remoteDir, IProgress<SendProgress> p, CancellationToken ct, Action<string>? nameChosen = null)
    {
        var total = LocalFile.Guard(localPath, () => new FileInfo(localPath).Length);
        var choice = await PatientAsync(() => RemoteNames.ChooseAsync(_sizeSource, _isOurs, SafeName(Path.GetFileName(localPath)), remoteDir, total, allowPartial: true,
            numbered: (stem, n, ext) => $"{stem}_{n}{ext}", cameFromHere: _cameFrom is null ? null : remote => _cameFrom(remote, localPath)), ct);
        var name = choice.Name;
        var remotePath = FtpSender.Join(remoteDir, name);
        nameChosen?.Invoke(name);
        if (choice.ExistingSize == total)
        {
            p.Report(new SendProgress(total, total, 0));
            return name;
        }
        if (choice.ExistingSize is not null)
            await _web.DeleteAsync(remotePath, ct);   // parcial nosso (RemoteNames só devolve arquivo existente se é nosso)

        var url = _server.Serve(localPath, name);
        var asked = false;
        try
        {
            await _web.DownloadAsync(remoteDir, url, ct);
            asked = true;

            var clock = Stopwatch.StartNew();
            var lastGrowth = Stopwatch.StartNew();
            long last = await PatientAsync(() => _sizeSource.SizeAsync(remotePath), ct) ?? 0;
            var first = last;
            var fullPolls = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(_pollInterval, ct);

                var size = await PatientAsync(() => _sizeSource.SizeAsync(remotePath), ct) ?? 0;
                if (size > total)
                    throw new TransferIncompleteException(Say.In($"{remotePath} no PS3 ({size}) é maior que o arquivo local ({total}).", $"{remotePath} on the PS3 ({size}) is larger than the local file ({total}).", $"{remotePath} en la PS3 ({size}) es más grande que el archivo del PC ({total})."));
                // Destino ainda vazio: o que cresce é o temporário do baixador.
                var seen = size > 0 ? size : Math.Min(total, await TempSizeAsync(name));
                if (seen != last) { last = seen; lastGrowth.Restart(); fullPolls = 0; }
                else if (size == 0 && seen == total && ++fullPolls >= PollsBeforeMoving)
                {
                    // Baixou inteiro e o console não moveu sozinho.
                    fullPolls = 0;
                    try { await _sizeSource.RenameAsync(TempDir + name, remotePath); lastGrowth.Restart(); }
                    catch (Exception e) when (e is not OperationCanceledException) { }   // sem FTP ou já movido: segue olhando
                }

                var secs = clock.Elapsed.TotalSeconds;
                p.Report(new SendProgress(seen, total, secs > 0 ? Math.Max(0, seen - first) / secs : 0));

                if (size == total && _server.Hits > 0) break;
                if (lastGrowth.Elapsed >= _stallTimeout)
                    throw new TransferIncompleteException(Say.In($"O PS3 parou de baixar {remotePath} em {seen} de {total} bytes.", $"The PS3 stopped downloading {remotePath} at {seen} of {total} bytes.", $"La PS3 dejó de descargar {remotePath} en {seen} de {total} bytes."));
            }
        }
        finally
        {
            _server.Stop();
            if (asked) await CloseTvNoticeAsync();
        }

        p.Report(new SendProgress(total, total, 0));
        return name;
    }

    /// <summary>
    /// Consulta por FTP que falha por conexão caída (o PS3 encerra a que ficou parada) é repetida, até o mesmo limite de
    /// tempo em que um envio parado é dado por perdido: uma falha só não derruba um arquivo que continua baixando.
    /// </summary>
    private async Task<T> PatientAsync<T>(Func<Task<T>> ask, CancellationToken ct)
    {
        var since = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try { return await ask(); }
            catch (IOException) when (since.Elapsed < _stallTimeout) { await Task.Delay(_pollInterval, ct); }
        }
    }

    /// <summary>
    /// O baixador do console deixa na TV um aviso ("Download concluído", ou o erro) esperando o botão ○. Este envio o
    /// fecha pelo controle virtual do webMAN e desliga o controle virtual em seguida. No menu, sem aviso aberto, o ○
    /// não faz nada. Se o console não atender, fica como está: o aviso não impede a instalação.
    /// </summary>
    private async Task CloseTvNoticeAsync()
    {
        try
        {
            await Task.Delay(_pollInterval < NoticeWait ? _pollInterval : NoticeWait);
            await _web.GetAsync("/pad.ps3?circle", CancellationToken.None);
            await Task.Delay(_pollInterval < NoticeWait ? _pollInterval : NoticeWait);
            await _web.GetAsync("/pad.ps3?off", CancellationToken.None);
        }
        catch (Exception) { }
    }

    private static readonly TimeSpan NoticeWait = TimeSpan.FromSeconds(2);

    private async Task<long> TempSizeAsync(string name)
    {
        try { return await _sizeSource.SizeAsync(TempDir + name) ?? 0; }
        catch (Exception e) when (e is not OperationCanceledException) { return 0; }
    }

    /// <summary>
    /// Nome que vai na URL e no PS3: só [A-Za-z0-9_.-] (acentos viram a letra sem acento; o resto vira "_"), como no script provado
    /// de 11/2026. Assim o nome que o webMAN grava é o mesmo que o envio confere, sem depender de como ele decodifica a URL.
    /// </summary>
    internal static string SafeName(string fileName)
    {
        var ext = SafePart(Path.GetExtension(fileName).TrimStart('.'));
        var stem = SafePart(Path.GetFileNameWithoutExtension(fileName)).Trim('_');
        if (stem.Length == 0) stem = "arquivo";
        return ext.Length == 0 ? stem : stem + "." + ext;
    }

    private static string SafePart(string s)
    {
        var plain = new System.Text.StringBuilder();
        foreach (var c in s.Normalize(System.Text.NormalizationForm.FormD))
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) plain.Append(c);
        var r = System.Text.RegularExpressions.Regex.Replace(plain.ToString(), @"[^A-Za-z0-9_\-\.]", "_");
        return System.Text.RegularExpressions.Regex.Replace(r, "_+", "_");
    }
}
