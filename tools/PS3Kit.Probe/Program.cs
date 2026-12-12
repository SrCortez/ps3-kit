// Ferramenta de bancada para os testes no PS3 real: usa as mesmas classes do programa, sem a tela.
// Não vai no pacote publicado. O endereço do PS3 vem sempre pela linha de comando.
using System.Diagnostics;
using System.Net;
using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;
using PS3Kit.Core.Transfer;
using PS3Kit.Core.WebMan;

if (args.Length < 2) return Usage();
var command = args[0];
var ip = args[1];
using var http = new HttpClient();
var web = new WebManClient(http, ip);
var registry = new SentRegistry(Path.Combine(Path.GetTempPath(), "ps3kit-probe", "enviados.json"));
var journal = new QueueJournal(Path.Combine(Path.GetTempPath(), "ps3kit-probe", "fila.json"));

try
{
    switch (command)
    {
        case "info":
            var info = await web.ProbeAsync(default);
            Console.WriteLine(info is null ? "sem resposta" : $"webMAN {info.Version}, firmware {info.Firmware}, {info.FreeGb} GB livres");
            return 0;

        case "list" when args.Length == 3:
            foreach (var e in await web.ListAsync(args[2], default))
                Console.WriteLine($"{(e.IsFolder ? "pasta" : "arq  ")} {e.SizeBytes,14} {e.Modified:yyyy-MM-dd HH:mm} {e.Name}");
            return 0;

        case "ftp" or "pull" when args.Length == 4:
            return await SendAsync(command == "pull", args[2], args[3]);

        case "rename" when args.Length == 4:
            // Troca de nome ou de pasta pelo FTP, só do que esta ferramenta enviou e nunca por cima de outro arquivo.
            if (!registry.IsOurs(args[2])) { Console.WriteLine("recusado: este caminho não foi enviado por esta ferramenta."); return 2; }
            if (!PS3Kit.Core.Library.LibraryReader.IsRemovableFile(args[2]) || !PS3Kit.Core.Library.LibraryReader.IsRemovableFile(args[3]))
            { Console.WriteLine("recusado: fora das pastas de conteúdo."); return 2; }
            await using (var renamer = new FluentFtpOps(ip))
            {
                if (await renamer.ExistsAsync(args[3])) { Console.WriteLine("recusado: o destino já existe."); return 2; }
                var clock = Stopwatch.StartNew();
                await renamer.RenameAsync(args[2], args[3]);
                registry.Remove(args[2]);
                registry.Add(args[3], 0);
                Console.WriteLine($"renomeado em {clock.ElapsedMilliseconds} ms");
            }
            return 0;

        case "del" when args.Length == 3:
            if (!registry.IsOurs(args[2])) { Console.WriteLine("recusado: este caminho não foi enviado por esta ferramenta."); return 2; }
            await web.DeleteAsync(args[2], default);
            registry.Remove(args[2]);
            Console.WriteLine("apagado");
            return 0;

        case "queue" when args.Length >= 3:
            var built = ItemClassifier.Build(args[2..]);
            foreach (var (path, reason) in built.Rejected) Console.WriteLine($"recusado {Path.GetFileName(path)}: {reason}");
            return await QueueAsync(built.Items.Select(i => new QueueWork(i)).ToList());

        case "sniff":
            // Não fala com o PS3: diz de que console é cada imagem de disco local (o endereço é ignorado).
            foreach (var (file, n) in args[2..].Select((f, n) => (f, n)))
                Console.WriteLine($"{n}: {Path.GetExtension(file)} -> {IsoSniffer.Detect(file)}");
            return 0;

        case "iso":
            // Não fala com o PS3: lê a lista de arquivos de cada imagem local e confere um arquivo pequeno contra a própria
            // imagem (o endereço é ignorado). Não mostra nomes.
            foreach (var (file, n) in args[2..].Select((f, n) => (f, n)))
            {
                try
                {
                    var entries = PS3Kit.Core.Tools.IsoImage.Read(file);
                    var files = entries.Where(e => !e.IsDirectory).ToList();
                    var total = PS3Kit.Core.Tools.IsoImage.TotalBytes(entries);
                    var size = new FileInfo(file).Length;
                    var big = files.Count(e => e.Extents.Count > 1);
                    Console.WriteLine($"{n}: {IsoSniffer.Detect(file)} | {files.Count} arquivos, {entries.Count - files.Count} pastas | conteúdo {total} de {size} bytes ({100.0 * total / size:0.0}%) | em trechos: {big} | nomes com minúscula: {entries.Any(e => e.Path.Any(char.IsLower))}");
                }
                catch (Exception e) when (e is PS3Kit.Core.Tools.IsoFormatException or IOException)
                {
                    Console.WriteLine($"{n}: FALHOU ({e.GetType().Name}) {e.Message}");
                }
            }
            return 0;

        case "compare":
            // Só leitura: compara um arquivo local com a cópia de mesmo nome no console (tamanho e MD5).
            var cmp = await PS3Kit.Core.Tools.Md5Check.CompareAsync(web, args[2], null, default);
            Console.WriteLine($"{cmp.Outcome} | local {cmp.LocalMd5} | console {cmp.RemoteMd5} | tamanho no console {cmp.RemoteSize}");
            return 0;

        case "library":
            // Só leitura: o que o leitor da biblioteca enxerga no console (nomes de arquivo não são mostrados, só contagens e tamanhos).
            var lib = await PS3Kit.Core.Library.LibraryReader.ReadAsync(web, default);
            foreach (var g in lib.GroupBy(i => i.Kind))
                Console.WriteLine($"{g.Key}: {g.Count()} item(ns), {g.Sum(i => i.SizeBytes ?? 0) / 1048576.0:0.0} MB em arquivos");
            foreach (var game in lib.Where(i => i.Kind == PS3Kit.Core.Library.LibraryKind.Game).Take(3))
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var title = await PS3Kit.Core.Library.LibraryReader.GameTitleAsync(web, game.Name, default);
                var size = await PS3Kit.Core.Library.LibraryReader.GameSizeAsync(web, game.Name, default);
                Console.WriteLine($"  jogo: nome {(title is null ? "ausente" : "lido (" + title.Length + " letras)")}, tamanho {(size is null ? "ausente" : (size.Value / 1073741824.0).ToString("0.0") + " GB")}, {sw.Elapsed.TotalSeconds:0.0} s");
            }
            return 0;

        case "resume":
            var saved = journal.Load();
            foreach (var e in saved) Console.WriteLine($"  diário: {Path.GetFileName(e.LocalPath)} = {e.Phase} ({e.RemoteName ?? "sem nome"})");
            var plan = await QueueReconciler.PlanAsync(saved, web, default);
            foreach (var w in plan) Console.WriteLine($"  plano:  {Path.GetFileName(w.Item.LocalPath)} -> {w.Step}");
            if (plan.Count == 0) { journal.Clear(); Console.WriteLine("nada a fazer: o PS3 já terminou tudo"); return 0; }
            return await QueueAsync(plan);

        default:
            return Usage();
    }
}
catch (Exception e)
{
    Console.WriteLine($"FALHA [{PartFailure.KindOf(e)}] {e.GetType().Name}: {e.Message}");
    return 1;
}

async Task<int> SendAsync(bool pull, string local, string remoteDir)
{
    await using var ftp = new FluentFtpOps(ip);
    using var server = pull ? new LocalFileServer(LocalFileServer.LocalIpFor(IPAddress.Parse(ip))) : null;
    ISender sender = pull ? new PullSender(web, ftp, server!, registry.IsOurs) : new FolderSender(ftp, registry.IsOurs, new FtpSender(ftp, registry.IsOurs));
    var size = new FileInfo(local).Length;
    var watch = Stopwatch.StartNew();
    var lastLine = TimeSpan.Zero;
    var progress = new Progress(p =>
    {
        if (watch.Elapsed - lastLine < TimeSpan.FromSeconds(10)) return;
        lastLine = watch.Elapsed;
        Console.WriteLine($"  {watch.Elapsed:mm\\:ss} {100.0 * p.Sent / Math.Max(1, p.Total):0.0}% {p.BytesPerSecond / 1048576:0.00} MB/s");
    });
    var name = await sender.SendAsync(local, remoteDir, progress, default, n => registry.Add(remoteDir + n, size));
    watch.Stop();
    Console.WriteLine($"OK {(pull ? "o PS3 puxou" : "FTP")} {size / 1048576.0:0.0} MB em {watch.Elapsed.TotalSeconds:0.0} s = {size / 1048576.0 / watch.Elapsed.TotalSeconds:0.00} MB/s -> {remoteDir}{name}");
    return 0;
}

async Task<int> QueueAsync(IReadOnlyList<QueueWork> work)
{
    await using var ftp = new FluentFtpOps(ip);
    var queue = new InstallQueue(web, new FolderSender(ftp, registry.IsOurs, new FtpSender(ftp, registry.IsOurs)), registry, SystemClock.Instance, journal);
    var watch = Stopwatch.StartNew();
    queue.PartChanged += (item, state, failure) =>
        Console.WriteLine($"  {watch.Elapsed:hh\\:mm\\:ss} {Path.GetFileName(item.LocalPath)}: {state}{(failure is null ? "" : $" [{failure.Kind}] {failure.Error?.Message}")}");
    queue.Notice += text => Console.WriteLine($"  {watch.Elapsed:hh\\:mm\\:ss} aviso: {text}");
    var skipped = await queue.RunAsync(work, default);
    Console.WriteLine($"fim em {watch.Elapsed:hh\\:mm\\:ss}; pulados: {skipped.Count}");
    return 0;
}

static int Usage()
{
    Console.WriteLine("""
        uso: probe info  <ip>
             probe list  <ip> <pasta remota>
             probe ftp   <ip> <arquivo local> <pasta remota/>
             probe pull  <ip> <arquivo local> <pasta remota/>
             probe del   <ip> <caminho remoto>      (só o que esta ferramenta enviou)
             probe queue <ip> <arquivos...>
             probe resume <ip>                      (continua a fila que o comando queue deixou pela metade)
        """);
    return 64;
}

sealed class Progress(Action<SendProgress> report) : IProgress<SendProgress>
{
    public void Report(SendProgress value) => report(value);
}
