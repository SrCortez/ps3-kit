namespace PS3Kit.Core.Transfer;

/// <summary>
/// A regra de nome remoto, comum aos dois envios: nunca sobrescreve arquivo de terceiros (usa "nome (2).ext"…); um arquivo
/// nosso com o mesmo nome é reaproveitado — completo (já enviado) ou, se <c>allowPartial</c>, parcial (retomado).
/// </summary>
public static class RemoteNames
{
    public sealed record Choice(string Name, long? ExistingSize);

    public static async Task<Choice> ChooseAsync(IFtpOps ops, Func<string, bool> isOurs, string fileName, string remoteDir, long total, bool allowPartial, Func<string, int, string, string>? numbered = null)
    {
        var first = await TryAsync(fileName);
        if (first != null) return first;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var n = 2; ; n++)
        {
            var c = await TryAsync((numbered ?? DefaultNumbered)(stem, n, ext));
            if (c != null) return c;
        }

        static string DefaultNumbered(string s, int n, string e) => $"{s} ({n}){e}";

        async Task<Choice?> TryAsync(string name)
        {
            var path = FtpSender.Join(remoteDir, name);
            var size = await ops.SizeAsync(path);
            if (size is null && !await ops.ExistsAsync(path)) return new Choice(name, null);
            if (!isOurs(path) || size is not { } s) return null;
            if (s == total || (allowPartial && s < total)) return new Choice(name, s);
            return null;
        }
    }
}
