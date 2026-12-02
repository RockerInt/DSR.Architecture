using System.Net;
using System.Text;

namespace Dsr.Architecture.Conformance.Core.Tests.Infrastructure;

/// <summary>A request as seen by the handler, with the headers the HttpClient merged in at send time.</summary>
internal sealed record RecordedRequest(HttpMethod Method, string Path, IReadOnlyDictionary<string, string[]> Headers)
{
    public bool HasHeader(string name) => Headers.ContainsKey(name);
}

/// <summary>
/// Deterministic in-process HTTP server stand-in. Replaces a loopback listener on a random port: no sockets, no port race.
/// State is per instance (K.2.4, K.2.6).
/// </summary>
internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    public const string SecretInErrorBody = "hunter2";

    private readonly object _gate = new();
    private readonly List<RecordedRequest> _requests = [];

    public IReadOnlyList<RecordedRequest> Requests
    {
        get { lock (_gate) return [.. _requests]; }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var headers = request.Headers.ToDictionary(h => h.Key, h => h.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
        lock (_gate) _requests.Add(new RecordedRequest(request.Method, path, headers));

        var (status, body) = path switch
        {
            "/camel" => (HttpStatusCode.OK, "{\"id\":7,\"name\":\"widget\"}"),
            "/pascal" => (HttpStatusCode.OK, "{\"Id\":7,\"Name\":\"widget\"}"),
            "/ok" => (HttpStatusCode.OK, "{\"Id\":1,\"Name\":\"ok\"}"),
            _ => (HttpStatusCode.InternalServerError, "{\"error\":\"db password=" + SecretInErrorBody + " leaked\"}"),
        };

        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        return Task.FromResult(response);
    }
}
