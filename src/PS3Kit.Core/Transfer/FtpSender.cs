using System.Diagnostics;

namespace PS3Kit.Core.Transfer;

/// <summary>Envia um arquivo por FTP, renomeando se o nome é de terceiros e retomando do ponto em que parou.</summary>
public sealed class FtpSender : ISender
{
    // Oito tentativas com estas esperas (mais os 10 s de cada conexão que não abre) cobrem uns 3 minutos sem rede.
    public const int MaxAttempts = 8;
    private static readonly TimeSpan[] DefaultDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30)];
    // Depois de uma queda no meio do envio, espera o arquivo sumir do PS3 ou ficar com o mesmo tamanho por 30 leituras
    // seguidas, de 5 em 5 s (2 min e meio); no máximo 5 min.
    private static readonly TimeSpan SettleStep = TimeSpan.FromSeconds(5);
    private const int SettleEqualReads = 30;
    private const int SettleMaxReads = 60;

    private readonly IFtpOps _ops;
    private readonly Func<string, bool> _isOurs;
    private readonly TimeSpan[] _retryDelays;
    private readonly Func<string, string, bool>? _cameFrom;

    /// <param name="isOurs">Diz se um caminho remoto foi criado por este app (registro de envios).</param>
    /// <param name="cameFrom">Diz se o que está num caminho remoto nosso veio deste arquivo do computador (caminho remoto, caminho local).</param>
    public FtpSender(IFtpOps ops, Func<string, bool> isOurs, TimeSpan[]? retryDelays = null, Func<string, string, bool>? cameFrom = null)
    {
        _cameFrom = cameFrom;
        _ops = ops;
        _isOurs = isOurs;
        _retryDelays = retryDelays is { Length: > 0 } ? retryDelays : DefaultDelays;
    }

    public async Task<string> SendAsync(string localPath, string remoteDir, IProgress<SendProgress> p, CancellationToken ct, Action<string>? nameChosen = null)
    {
        var total = LocalFile.Guard(localPath, () => new FileInfo(localPath).Length);
        var name = await ChooseNameAsync(localPath, remoteDir, total, ct);
        var remotePath = Join(remoteDir, name);
        nameChosen?.Invoke(name);

        var clock = Stopwatch.StartNew();
        long startedAt = -1;
        var dropped = false;      // a conexão caiu com dados indo, e o PS3 ainda pode mexer no arquivo
        var uploading = false;
        long lastSent = 0;
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // A consulta de tamanho também reconecta após uma queda: fica dentro da retentativa.
                var offset = await _ops.SizeAsync(remotePath) ?? 0;
                // Visto no console (12/12/2026), com a rede cortada 30 s no meio de um envio. A sessão antiga do PS3
                // continua viva depois da queda e faz uma de duas coisas com o arquivo:
                //  - recebe o que tinha ficado na fila da conexão antiga do Windows (51 KB a mais, já com o envio
                //    retomado) e fecha o arquivo; ou
                //  - desiste por tempo e APAGA o arquivo (está no código do webMAN: envio que termina em erro apaga o
                //    parcial). Medido: uns 2 min depois da queda, mesmo com o envio novo já terminado e conferido.
                // Por isso, depois de uma queda, o envio só continua quando o arquivo some (recomeça do zero) ou fica
                // parado por mais tempo que essa desistência (retoma de onde está).
                if (dropped) { offset = await SettledSizeAsync(remotePath, offset, ct); dropped = false; startedAt = offset; clock.Restart(); }
                if (offset > total) throw new TransferIncompleteException(Say.In($"{remotePath} no PS3 já é maior ({offset}) que o arquivo local ({total}).", $"{remotePath} on the PS3 is already larger ({offset}) than the local file ({total}).", $"{remotePath} en la PS3 ya es más grande ({offset}) que el archivo del PC ({total})."));
                if (startedAt < 0 || offset < startedAt) startedAt = offset;
                if (offset < total || total == 0)
                {
                    await using var file = LocalFile.Guard(localPath, () => new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true));
                    file.Seek(offset, SeekOrigin.Begin);
                    uploading = true;
                    await using var reporting = new ReportingStream(file, localPath, ct, sent =>
                    {
                        lastSent = sent;
                        var secs = clock.Elapsed.TotalSeconds;
                        var speed = secs > 0 ? (sent - startedAt) / secs : 0;
                        p.Report(new SendProgress(sent, total, speed));
                    }, offset);
                    await _ops.AppendFromAsync(reporting, remotePath, offset);
                    uploading = false;
                }

                var remoteSize = await _ops.SizeAsync(remotePath);
                if (remoteSize != total)
                    throw new TransferIncompleteException(Say.In($"Tamanho no PS3 ({remoteSize?.ToString() ?? "ausente"}) difere do local ({total}) em {remotePath}.", $"Size on the PS3 ({remoteSize?.ToString() ?? "missing"}) differs from the local one ({total}) for {remotePath}.", $"El tamaño en la PS3 ({remoteSize?.ToString() ?? "ausente"}) no coincide con el del PC ({total}) en {remotePath}."));
                break;
            }
            catch (IOException) when (attempt < MaxAttempts)
            {
                // Conexão que só estava velha (parada durante uma instalação) não deixa nada pendurado no PS3.
                if (uploading) { dropped = true; uploading = false; p.Report(new SendProgress(lastSent, total, 0, Waiting: true)); }
                await Task.Delay(DelayFor(attempt), ct);
            }
        }

        p.Report(new SendProgress(total, total, 0));
        return name;
    }

    /// <summary>
    /// Escolhe o nome remoto com a mesma retentativa do envio. Entre uma parte e outra a conexão FTP fica parada durante a
    /// instalação (uns 15 min por parte) e o PS3 a encerra: a primeira consulta falha e a seguinte já reconecta.
    /// </summary>
    private async Task<string> ChooseNameAsync(string localPath, string remoteDir, long total, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await _ops.EnsureDirAsync(remoteDir);
                return (await RemoteNames.ChooseAsync(_ops, _isOurs, Path.GetFileName(localPath), remoteDir, total, allowPartial: true,
                    cameFromHere: _cameFrom is null ? null : remote => _cameFrom(remote, localPath))).Name;
            }
            catch (IOException) when (attempt < MaxAttempts)
            {
                await Task.Delay(DelayFor(attempt), ct);
            }
        }
    }

    /// <summary>Lê o tamanho até o arquivo sumir ou ficar parado por várias leituras seguidas.</summary>
    private async Task<long> SettledSizeAsync(string remotePath, long first, CancellationToken ct)
    {
        var wait = _retryDelays[0] < SettleStep ? _retryDelays[0] : SettleStep;
        var last = first;
        var equal = 0;
        for (var i = 0; i < SettleMaxReads && equal < SettleEqualReads; i++)
        {
            await Task.Delay(wait, ct);
            var read = await _ops.SizeAsync(remotePath);
            if (read is not { } now) return 0;   // o PS3 apagou: a sessão antiga acabou, recomeça do zero
            equal = now == last ? equal + 1 : 0;
            last = now;
        }
        return last;
    }

    private TimeSpan DelayFor(int attempt) => _retryDelays[Math.Min(attempt, _retryDelays.Length) - 1];

    internal static string Join(string dir, string name) => dir.TrimEnd('/') + "/" + name.TrimStart('/');

    /// <summary>Repassa a leitura contando bytes enviados e avisando o progresso.</summary>
    private sealed class ReportingStream(Stream inner, string path, CancellationToken ct, Action<long> report, long start) : Stream
    {
        private long _sent = start;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => _sent; set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ct.ThrowIfCancellationRequested();
            int n;
            try { n = await inner.ReadAsync(buffer, cancellationToken); }
            catch (IOException e) { throw new LocalFileException(path, e); }
            _sent += n;
            if (n > 0) report(_sent);
            return n;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ct.ThrowIfCancellationRequested();
            var n = LocalFile.Guard(path, () => inner.Read(buffer, offset, count));
            _sent += n;
            if (n > 0) report(_sent);
            return n;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
