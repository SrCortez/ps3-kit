namespace PS3Kit.Core.Transfer;

/// <param name="Waiting">A conexão caiu no meio do envio e ele espera o PS3 para continuar sozinho.</param>
public sealed record SendProgress(long Sent, long Total, double BytesPerSecond, bool Waiting = false);

public interface ISender
{
    /// <summary>Envia o arquivo para <paramref name="remoteDir"/>; devolve o nome final no PS3.</summary>
    /// <param name="nameChosen">Chamado com o nome remoto escolhido antes do primeiro byte, para o parcial já contar como nosso.</param>
    Task<string> SendAsync(string localPath, string remoteDir, IProgress<SendProgress> p, CancellationToken ct, Action<string>? nameChosen = null);
}

/// <summary>Operações FTP mínimas, para o envio ser testável sem servidor.</summary>
public interface IFtpOps
{
    /// <summary>Tamanho do arquivo remoto; null se não existe.</summary>
    Task<long?> SizeAsync(string path);
    /// <summary>Anexa o conteúdo de <paramref name="s"/> (já posicionado em <paramref name="offset"/>) ao arquivo remoto.</summary>
    Task AppendFromAsync(Stream s, string path, long offset);
    Task<bool> ExistsAsync(string path);
    /// <summary>Cria a pasta se ela não existe (um console que nunca recebeu um jogo de PSP não tem a PSPISO).</summary>
    Task EnsureDirAsync(string dir) => Task.CompletedTask;

    /// <summary>Se a pasta existe no PS3, com ou sem arquivos dentro.</summary>
    Task<bool> DirExistsAsync(string dir) => Task.FromResult(false);

    /// <summary>Apaga um arquivo do PS3. Só para arquivo que este programa criou.</summary>
    Task DeleteAsync(string path) => Task.FromException(new NotSupportedException());

    /// <summary>Muda um arquivo de lugar dentro do PS3 (mesmo disco: é instantâneo).</summary>
    Task RenameAsync(string from, string to) => Task.FromException(new NotSupportedException());
}

/// <summary>O PS3 recusou o usuário ou a senha do FTP. Tentar de novo com os mesmos dados não adianta.</summary>
public sealed class FtpLoginException(Exception inner) : Exception(Say.In("O PS3 recusou o usuário ou a senha do FTP.", "The PS3 refused the FTP user or password.", "La PS3 rechazó el usuario o la contraseña del FTP."), inner);

/// <summary>O PC não conseguiu abrir a porta em que o PS3 viria buscar o arquivo (modo "o PS3 puxa").</summary>
public sealed class LocalPortException : IOException
{
    public LocalPortException(int port, Exception inner) : base(Say.In($"Não foi possível abrir a porta {port} para o PS3 baixar o arquivo.", $"Could not open port {port} for the PS3 to download the file.", $"No se pudo abrir el puerto {port} para que la PS3 descargue el archivo."), inner)
    {
        Port = port;
    }

    public int Port { get; }
}

/// <summary>O envio terminou, mas o tamanho no PS3 difere do arquivo local.</summary>
public sealed class TransferIncompleteException : Exception
{
    public TransferIncompleteException(string message) : base(message) { }
}
