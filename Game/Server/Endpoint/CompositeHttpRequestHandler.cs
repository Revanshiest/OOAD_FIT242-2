using System.Net;

namespace GameServer.Endpoint;

public sealed class CompositeHttpRequestHandler(IEnumerable<IAuthHttpRequestHandler> handlers) : IAuthHttpRequestHandler
{
    private static readonly AuthHttpResponse NotFoundResponse = new(
        HttpStatusCode.NotFound,
        """{"errorCode":"RouteNotFound","message":"Requested route was not found."}""");

    private readonly IAuthHttpRequestHandler[] _handlers =
        (handlers ?? throw new ArgumentNullException(nameof(handlers))).ToArray();

    public bool CanHandle(string path) =>
        _handlers.Any(handler => handler.CanHandle(path));

    public Task<AuthHttpResponse> HandleAsync(AuthHttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IAuthHttpRequestHandler? matchingHandler = _handlers.FirstOrDefault(handler => handler.CanHandle(request.Path));
        return matchingHandler is null
            ? Task.FromResult(NotFoundResponse)
            : matchingHandler.HandleAsync(request, cancellationToken);
    }
}
