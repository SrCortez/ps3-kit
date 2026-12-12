namespace PS3Kit.Core.Tests.WebMan;

/// <summary>HttpMessageHandler que responde por caminho e guarda as requisições recebidas.</summary>
public sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Dictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>> _routes = new();
    public List<Uri> Requests { get; } = new();

    public FakeHttpHandler On(string absolutePath, string body) =>
        On(absolutePath, _ => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) }));

    public FakeHttpHandler On(string absolutePath, Func<CancellationToken, Task<HttpResponseMessage>> handler)
    {
        _routes[absolutePath] = handler;
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request.RequestUri!);
        return _routes.TryGetValue(request.RequestUri!.AbsolutePath, out var h)
            ? h(ct)
            : Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }
}
