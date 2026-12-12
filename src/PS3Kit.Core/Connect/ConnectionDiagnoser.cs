using System.Net;

namespace PS3Kit.Core.Connect;

/// <summary>Causas prováveis de uma conexão ruim com o PS3; cada uma tem um texto em Strings.resx (Hint_&lt;Nome&gt;).</summary>
public enum Hint { WrongSubnet, GuestOrIsolation, Ps3WifiSlow, WebManNotLoaded, FtpBlocked, WebManReduced }

/// <param name="TypedIp">IP que o usuário digitou (null se achado pela busca).</param>
/// <param name="LocalIps">Endereços IPv4 das placas ativas do PC.</param>
/// <param name="MeasuredMBps">Velocidade medida de envio, se já houve envio.</param>
/// <param name="ReducedEdition">O webMAN é de uma edição reduzida (Lite, Standard).</param>
public sealed record DiagnosisInput(string? TypedIp, IPAddress[] LocalIps, bool PingOk, bool HttpOk, bool FtpOk, double? MeasuredMBps, bool ReducedEdition = false);

public static class ConnectionDiagnoser
{
    /// <summary>Velocidade abaixo da qual o PS3 provavelmente está no Wi-Fi.</summary>
    public const double SlowMBps = 3;

    public static IReadOnlyList<Hint> Diagnose(DiagnosisInput i)
    {
        var hints = new List<Hint>();

        var typed = i.TypedIp is null ? null : IPAddress.TryParse(i.TypedIp, out var p) ? p : null;
        var wrongSubnet = typed is not null && !i.LocalIps.Any(l => SameSubnet24(l, typed));
        if (wrongSubnet) hints.Add(Hint.WrongSubnet);

        if (!wrongSubnet)
        {
            if (!i.PingOk && !i.HttpOk)
            {
                hints.Add(Hint.GuestOrIsolation);
                hints.Add(Hint.WebManNotLoaded);
            }
            else if (i.PingOk && !i.HttpOk)
            {
                hints.Add(Hint.WebManNotLoaded);
            }
            else if (i.HttpOk && !i.FtpOk)
            {
                hints.Add(Hint.FtpBlocked);
            }
        }

        if (i.MeasuredMBps is < SlowMBps) hints.Add(Hint.Ps3WifiSlow);
        if (i.HttpOk && i.ReducedEdition) hints.Add(Hint.WebManReduced);
        return hints;
    }

    internal static bool SameSubnet24(IPAddress a, IPAddress b)
    {
        if (a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
            || b.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var x = a.GetAddressBytes();
        var y = b.GetAddressBytes();
        return x[0] == y[0] && x[1] == y[1] && x[2] == y[2];
    }
}
