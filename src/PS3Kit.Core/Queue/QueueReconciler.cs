using PS3Kit.Core.Items;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Queue;

/// <summary>
/// Retomada: junta o que o diário dizia com o que o PS3 mostra agora e decide de onde cada parte recomeça.
/// O diário é o que o programa sabia; o console pode ter terminado uma instalação sozinho, ou ter sido desligado.
/// </summary>
public static class QueueReconciler
{
    /// <summary>
    /// O que falta fazer, na ordem do diário. Partes com resultado não voltam. Lança se o PS3 não responde à listagem:
    /// sem ver o console não dá para decidir, e adivinhar aqui pediria uma instalação repetida ou daria por instalado o que sumiu.
    /// </summary>
    public static async Task<IReadOnlyList<QueueWork>> PlanAsync(IReadOnlyList<JournalEntry> entries, IWebMan web, CancellationToken ct)
    {
        var listings = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        async Task<bool> OnPs3Async(JournalEntry e)
        {
            if (!listings.TryGetValue(e.RemoteDir, out var names))
            {
                names = (await web.ListAsync(e.RemoteDir, ct)).Where(x => !x.IsFolder).Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
                listings[e.RemoteDir] = names;
            }
            return names.Contains(e.RemoteName!);
        }

        var work = new List<QueueWork>();
        foreach (var e in entries)
        {
            if (e.IsFinal) continue;
            var item = e.ToItem();
            var sent = e.Phase is JournalPhase.Sent or JournalPhase.InstallRequested && e.RemoteName is not null;
            if (!sent) { work.Add(new QueueWork(item)); continue; }               // na fila ou enviando: o envio retoma sozinho
            if (e.Kind != ItemKind.Package) continue;                             // tema ou ISO enviados: nada mais a fazer

            var there = await OnPs3Async(e);
            if (e.Phase == JournalPhase.Sent)
                work.Add(there ? new QueueWork(item, ResumeStep.Install, e.RemoteName) : new QueueWork(item));
            else if (there)
                work.Add(new QueueWork(item, ResumeStep.WatchInstall, e.RemoteName));
            // instalação pedida e o pacote sumiu: o PS3 terminou e apagou. Nada a fazer.
        }
        return work;
    }

    /// <summary>Quantas partes do diário já tinham um resultado ou foram dadas como instaladas pela conferência.</summary>
    public static int AlreadyDone(IReadOnlyList<JournalEntry> entries, IReadOnlyList<QueueWork> plan) => entries.Count - plan.Count;
}
