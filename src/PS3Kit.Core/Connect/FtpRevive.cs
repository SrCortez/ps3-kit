using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Connect;

/// <summary>
/// O webMAN responde, mas a porta do FTP não: pede a ele que ligue o FTP (<c>/netstatus.ps3?start-ftp</c>) e confere de novo.
/// Se o FTP está desligado de propósito (modo usuário), o pedido é recusado e nada muda.
/// </summary>
public static class FtpRevive
{
    public const string StartCommand = "/netstatus.ps3?start-ftp";
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(1.5);
    public const int Checks = 3;

    /// <param name="portOpen">Testa a porta do FTP agora.</param>
    /// <returns>true se a porta abriu depois do pedido.</returns>
    public static async Task<bool> TryAsync(IWebMan web, Func<Task<bool>> portOpen, Func<TimeSpan, Task> delay, CancellationToken ct)
    {
        try { await web.GetAsync(StartCommand, ct); }
        catch (WebManUnreachableException) { return false; }   // recusado ou sem resposta: fica a dica de sempre

        for (var i = 0; i < Checks; i++)
        {
            await delay(Wait);
            if (await portOpen()) return true;
        }
        return false;
    }
}
