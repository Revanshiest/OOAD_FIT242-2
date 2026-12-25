using System.Collections.Frozen;
using System.Net;

namespace GameWeb;

public sealed class StaticFileHttpRouteHandler : GameServer.Endpoint.IAuthHttpRequestHandler
{
    public const string ContentSecurityPolicyValue =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";

    private const string UiPrefix = "/ui";

    private static readonly FrozenDictionary<string, string> MimeTypesByExtension =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".html"] = "text/html; charset=utf-8",
            [".css"] = "text/css; charset=utf-8",
            [".js"] = "application/javascript; charset=utf-8",
            [".svg"] = "image/svg+xml",
            [".json"] = "application/json; charset=utf-8"
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> RootAssetNames =
        new[]
        {
            "/index.html",
            "/style.css",
            "/api.js",
            "/app.js",
            "/arena.js",
            "/orbit.svg"
        }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private readonly string _webRootFullPath;
    private readonly IReadOnlyDictionary<string, string> _securityHeaders;

    public StaticFileHttpRouteHandler(string webRootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(webRootDirectory);
        _webRootFullPath = Path.GetFullPath(webRootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _securityHeaders = new Dictionary<string, string>
        {
            ["Content-Security-Policy"] = ContentSecurityPolicyValue,
            ["X-Content-Type-Options"] = "nosniff",
            ["Referrer-Policy"] = "no-referrer"
        };
    }

    public bool CanHandle(string path)
    {
        string normalized = NormalizePath(path);
        return string.Equals(normalized, UiPrefix, StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith($"{UiPrefix}/", StringComparison.OrdinalIgnoreCase)
            || RootAssetNames.Contains(normalized);
    }

    public Task<GameServer.Endpoint.AuthHttpResponse> HandleAsync(
        GameServer.Endpoint.AuthHttpRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!string.Equals(request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(new GameServer.Endpoint.AuthHttpResponse(
                HttpStatusCode.MethodNotAllowed,
                """{"errorCode":"MethodNotAllowed","message":"HTTP method must be GET."}""",
                "application/json",
                _securityHeaders));
        }

        string? relativePath = ResolveRelativeFilePath(request.Path);
        if (relativePath is null)
        {
            return Task.FromResult(CreateNotFoundResponse());
        }

        string? resolvedPath = TryResolveSafeFilePath(relativePath);
        if (resolvedPath is null || !File.Exists(resolvedPath))
        {
            return Task.FromResult(CreateNotFoundResponse());
        }

        string extension = Path.GetExtension(resolvedPath);
        if (!MimeTypesByExtension.TryGetValue(extension, out string? contentType))
        {
            return Task.FromResult(CreateNotFoundResponse());
        }

        string content = File.ReadAllText(resolvedPath);
        return Task.FromResult(new GameServer.Endpoint.AuthHttpResponse(
            HttpStatusCode.OK,
            content,
            contentType,
            _securityHeaders));
    }

    private string? TryResolveSafeFilePath(string relativePath)
    {
        if (relativePath.Contains('\0', StringComparison.Ordinal)
            || relativePath.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        string sanitized = relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        string candidatePath = Path.GetFullPath(Path.Combine(_webRootFullPath, sanitized));
        string expectedPrefix = _webRootFullPath + Path.DirectorySeparatorChar;
        return candidatePath.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase)
            ? candidatePath
            : null;
    }

    private static string? ResolveRelativeFilePath(string rawPath)
    {
        string decodedPath = Uri.UnescapeDataString(NormalizePath(rawPath));
        if (decodedPath.Contains('\0', StringComparison.Ordinal)
            || decodedPath.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        if (string.Equals(decodedPath, UiPrefix, StringComparison.OrdinalIgnoreCase)
            || string.Equals(decodedPath, $"{UiPrefix}/", StringComparison.OrdinalIgnoreCase))
        {
            return "index.html";
        }

        if (decodedPath.StartsWith($"{UiPrefix}/", StringComparison.OrdinalIgnoreCase))
        {
            string nested = decodedPath[(UiPrefix.Length + 1)..];
            return string.IsNullOrWhiteSpace(nested) ? "index.html" : nested;
        }

        return RootAssetNames.Contains(decodedPath)
            ? decodedPath.TrimStart('/')
            : null;
    }

    private GameServer.Endpoint.AuthHttpResponse CreateNotFoundResponse() =>
        new(
            HttpStatusCode.NotFound,
            """{"errorCode":"AssetNotFound","message":"Static asset was not found."}""",
            "application/json",
            _securityHeaders);

    private static string NormalizePath(string? path)
    {
        string trimmed = (path ?? string.Empty).Trim();
        return trimmed.Length > 1 ? trimmed.TrimEnd('/') : trimmed;
    }
}
