using System.Net;

namespace GameServer.Endpoint;

public sealed record AuthHttpRequest(
    string HttpMethod,
    string Path,
    string? AuthorizationHeader,
    string RequestBody,
    string? QueryString = null);

public sealed record AuthHttpResponse(
    HttpStatusCode StatusCode,
    string JsonBody,
    string ContentType = "application/json",
    IReadOnlyDictionary<string, string>? Headers = null);

public interface IHttpRequestHandler
{
    bool CanHandle(string path);
    Task<AuthHttpResponse> HandleAsync(AuthHttpRequest request, CancellationToken cancellationToken);
}

public sealed class NullHttpRequestHandler : IHttpRequestHandler
{
    private static readonly AuthHttpResponse NotFoundResponse = new(HttpStatusCode.NotFound, "{}");

    public bool CanHandle(string path) => false;

    public Task<AuthHttpResponse> HandleAsync(AuthHttpRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(NotFoundResponse);
}
