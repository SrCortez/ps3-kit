namespace PS3Kit.Core.Transfer;

/// <summary>
/// Modo "o PS3 puxa" com rede de segurança: arquivo acima de <see cref="MaxPullBytes"/> vai por FTP. Hoje não há teto:
/// a falha de 11/12/2026 com um arquivo de 4,3 GB, lida então como limite do console, era defeito do envio (olhava só a
/// pasta de destino, e o console baixa primeiro para uma temporária). Com isso corrigido, o console real baixou inteiros
/// arquivos de 2 GB, 3,9 GB e 4,3 GB (12/12/2026).
/// Só pacote (.pkg) é puxado. Visto no PS3 real (12/12/2026): o baixador grava tema em <c>theme/theme</c>, fora de onde
/// o envio confere, e não aceita imagem de disco: fica parado em "baixando arquivo" e trava os pedidos seguintes até o
/// menu do PS3 ser recarregado. Esses tipos vão por FTP mesmo com o modo ligado.
/// </summary>
public sealed class SizeRoutedSender(ISender pull, ISender ftp, long maxPullBytes = SizeRoutedSender.MaxPullBytes) : ISender
{
    /// <summary>Sem teto. O parâmetro do construtor fica para o dia em que um console mostrar um limite de verdade.</summary>
    public const long MaxPullBytes = long.MaxValue;

    public Task<string> SendAsync(string localPath, string remoteDir, IProgress<SendProgress> p, CancellationToken ct, Action<string>? nameChosen = null)
    {
        var isPackage = string.Equals(Path.GetExtension(localPath), ".pkg", StringComparison.OrdinalIgnoreCase);
        var sender = !isPackage || new FileInfo(localPath).Length > maxPullBytes ? ftp : pull;
        return sender.SendAsync(localPath, remoteDir, p, ct, nameChosen);
    }
}
