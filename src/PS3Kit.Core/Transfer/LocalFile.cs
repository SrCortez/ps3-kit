namespace PS3Kit.Core.Transfer;

/// <summary>
/// O arquivo deste computador não pôde ser lido (apagado, em uso, disco retirado). Não é <see cref="IOException"/> de
/// propósito: o envio retenta <see cref="IOException"/> como queda de rede, e a tela diria que o PS3 sumiu.
/// </summary>
public sealed class LocalFileException(string path, Exception inner)
    : Exception(Say.In($"Não foi possível ler {path}.", $"Could not read {path}.", $"No se pudo leer {path}."), inner);

internal static class LocalFile
{
    /// <summary>Roda uma leitura do disco deste computador; a falha dela vira <see cref="LocalFileException"/>.</summary>
    public static T Guard<T>(string path, Func<T> read)
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new LocalFileException(path, e); }
    }
}
