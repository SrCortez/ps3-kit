namespace PS3Kit.Core.Transfer;

/// <summary>
/// A regra de nome remoto, comum aos dois envios: nunca sobrescreve arquivo de terceiros (usa "nome (2).ext"…); um arquivo
/// nosso com o mesmo nome é reaproveitado — completo (já enviado) ou, se <c>allowPartial</c>, parcial (retomado) —, mas só
/// se veio deste mesmo arquivo do computador: continuar o envio de outro misturaria os dois. Vindo de outro, capa e tema são
/// trocados (o nosso antigo é apagado) e o resto ganha nome novo, sem perder o que já estava lá.
/// </summary>
public static class RemoteNames
{
    public sealed record Choice(string Name, long? ExistingSize);

    private static readonly string[] Replaceable = [".jpg", ".jpeg", ".png", ".p3t"];

    public static async Task<Choice> ChooseAsync(IFtpOps ops, Func<string, bool> isOurs, string fileName, string remoteDir, long total, bool allowPartial, Func<string, int, string, string>? numbered = null,
        Func<string, bool>? cameFromHere = null)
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
            if (cameFromHere is not null && !cameFromHere(path))
            {
                if (!Replaceable.Contains(Path.GetExtension(name).ToLowerInvariant())) return null;
                await ops.DeleteAsync(path);
                return new Choice(name, null);
            }
            if (s == total || (allowPartial && s < total)) return new Choice(name, s);
            return null;
        }
    }
}
