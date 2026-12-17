namespace PS3Kit.Core.Queue;

/// <remarks>
/// <see cref="Unconfirmed"/>: o arquivo chegou e a instalação foi pedida, mas nada provou que ela aconteceu (o pacote
/// continua em packages/ e a pasta de jogos não mudou). Não é falha e não interrompe as outras partes do jogo.
/// </remarks>
public enum PartState { Waiting, Sending, Installing, Done, Unconfirmed, Skipped, Failed }

/// <summary>De onde uma parte recomeça numa fila retomada.</summary>
public enum ResumeStep
{
    /// <summary>Do envio (o envio retoma o parcial e não reenvia arquivo completo).</summary>
    Send,
    /// <summary>O arquivo já está inteiro no PS3: pedir a instalação e acompanhar.</summary>
    Install,
    /// <summary>A instalação já tinha sido pedida: observar antes de pedir de novo.</summary>
    WatchInstall,
}

/// <summary>Uma parte a fazer e de onde ela começa. <paramref name="RemoteName"/> é o nome no PS3 quando o envio já passou.</summary>
public sealed record QueueWork(Items.QueueItem Item, ResumeStep Step = ResumeStep.Send, string? RemoteName = null);

/// <summary>Jogo pulado por ficar parado; <see cref="StalledFor"/> = tempo sem progresso com o PS3 respondendo.</summary>
public sealed record SkippedGame(string GameKey, string Title, TimeSpan StalledFor);

/// <summary>Por que uma parte não terminou. A tela traduz cada tipo para um texto seu; o detalhe técnico fica em <see cref="PartFailure.Error"/>.</summary>
/// <remarks>
/// <see cref="LocalPort"/>: o PC não abriu a porta do modo "o PS3 puxa". <see cref="Refused"/>: o PS3 respondeu, mas recusou o
/// pedido de envio. <see cref="LocalFile"/>: o arquivo deste computador não pôde ser lido. <see cref="InstallRefused"/>: o arquivo chegou e o PS3 recusou o pedido de instalação.
/// </remarks>
public enum FailureKind { Space, SendIncomplete, Unreachable, LocalPort, FtpLogin, Refused, InstallRefused, Stalled, Unexpected, LocalFile }

/// <summary>Falha de uma parte: o tipo, a exceção (só para o registro) e, em <see cref="FailureKind.Space"/>, os números.</summary>
public sealed record PartFailure(FailureKind Kind, Exception? Error = null, double? FreeGb = null, double? NeededGb = null)
{
    public static FailureKind KindOf(Exception e) => e switch
    {
        Transfer.TransferIncompleteException => FailureKind.SendIncomplete,
        Transfer.LocalPortException => FailureKind.LocalPort,
        Transfer.LocalFileException => FailureKind.LocalFile,
        Transfer.FtpLoginException => FailureKind.FtpLogin,
        WebMan.WebManUnreachableException { StatusCode: not null } => FailureKind.Refused,
        WebMan.WebManUnreachableException or IOException or System.Net.Sockets.SocketException or HttpRequestException => FailureKind.Unreachable,
        _ => FailureKind.Unexpected,
    };
}
