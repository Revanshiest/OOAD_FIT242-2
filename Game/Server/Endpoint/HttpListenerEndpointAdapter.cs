using System.Collections.Frozen;
using System.Net;
using System.Globalization;
using static GameServer.Endpoint.InboundMessageFields;
using System.Text;
using System.Text.Json;

namespace GameServer.Endpoint;

public sealed class HttpListenerEndpointAdapter : IDisposable
{
    private const int MaximumConcurrentRequests = 256;
    private const int MaximumPortNumber = 65535;
    private const string HealthStatusJson = """{"status":"running"}""";
    private readonly JsonSerializerOptions responseSerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly IEndpoint _endpoint;
    private readonly IHttpRequestHandler _routeHandler;
    private readonly HttpListener _listener = new();
    private readonly Dictionary<string, Action<HttpListenerContext>> _methodHandlers;
    private readonly object _lifecycle = new();
    private int _isStopped;
    private int _requestsInProgress;

    private static readonly FrozenDictionary<EndpointRejectionReason, HttpStatusCode> RejectionStatusCodes =
        new Dictionary<EndpointRejectionReason, HttpStatusCode>
        {
            [EndpointRejectionReason.ServerStopping] = HttpStatusCode.ServiceUnavailable,
            [EndpointRejectionReason.WorkerQueueFull] = HttpStatusCode.UnprocessableEntity,
            [EndpointRejectionReason.AuthenticationFailed] = HttpStatusCode.UnprocessableEntity,
            [EndpointRejectionReason.MalformedMessage] = HttpStatusCode.UnprocessableEntity,
            [EndpointRejectionReason.RateLimited] = HttpStatusCode.UnprocessableEntity,
            [EndpointRejectionReason.PayloadTooLarge] = HttpStatusCode.UnprocessableEntity,
            [EndpointRejectionReason.ForbiddenCommand] = HttpStatusCode.Forbidden,
            [EndpointRejectionReason.ServerUnavailable] = HttpStatusCode.ServiceUnavailable
        }.ToFrozenDictionary();

    public HttpListenerEndpointAdapter(IEndpoint endpoint, int port)
        : this(endpoint, port, new NullHttpRequestHandler(), "127.0.0.1")
    {
    }

    public HttpListenerEndpointAdapter(IEndpoint endpoint, int port, IHttpRequestHandler routeHandler)
        : this(endpoint, port, routeHandler, "127.0.0.1")
    {
    }

    public HttpListenerEndpointAdapter(
        IEndpoint endpoint,
        int port,
        IHttpRequestHandler routeHandler,
        string bindAddress)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(routeHandler);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1, nameof(port));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, MaximumPortNumber, nameof(port));
        string normalizedHost = ValidateBindAddress(bindAddress);

        _endpoint = endpoint;
        _routeHandler = routeHandler;
        Port = port;
        BindAddress = normalizedHost;
        string prefixHost = normalizedHost == IPAddress.Any.ToString() ? "*" : normalizedHost;
        _listener.Prefixes.Add($"http://{prefixHost}:{port}/");

        _methodHandlers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["GET"] = RespondToGetRequest,
            ["POST"] = SubmitCommandFromBody
        };
    }

    public string BindAddress { get; }

    private static string ValidateBindAddress(string bindAddress)
    {
        string trimmed = (bindAddress ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, "127.0.0.1", StringComparison.Ordinal))
        {
            return "127.0.0.1";
        }

        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return "localhost";
        }

        return IPAddress.TryParse(trimmed, out IPAddress? address)
            && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            ? address.ToString()
            : throw new ArgumentException("Bind address must be a valid IPv4 address or localhost.", nameof(bindAddress));
    }

    public int Port { get; }

    public bool IsStopped => Volatile.Read(ref _isStopped) == 1;

    public void Start()
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(IsStopped, this);
            if (_listener.IsListening) return;
            _listener.Start();
            AcceptNext();
        }
    }

    private void AcceptNext() =>
        _ = _listener.GetContextAsync().ContinueWith(OnAccepted, TaskScheduler.Default);

    private void OnAccepted(Task<HttpListenerContext> incoming)
    {
        try
        {
            var context = incoming.GetAwaiter().GetResult();
            lock (_lifecycle)
            {
                if (IsStopped)
                {
                    context.Response.Close();
                    return;
                }
                AcceptNext();
            }
            ScheduleRequest(context);
        }
        catch (Exception exception)
        {
            if (!IsStopped) global::Game.OperationFailures.Record("http.accept", exception);
        }
    }

    public void Stop()
    {
        lock (_lifecycle)
        {
            if (Interlocked.Exchange(ref _isStopped, 1) == 0) _listener.Close();
        }
    }

    public void Dispose() => Stop();

    private void ScheduleRequest(HttpListenerContext context)
    {
        if (Interlocked.Increment(ref _requestsInProgress) <= MaximumConcurrentRequests
            && ThreadPool.QueueUserWorkItem(ServeHttpRequest, context, preferLocal: false))
        {
            return;
        }

        Interlocked.Decrement(ref _requestsInProgress);
        WriteRejection(context, EndpointRejectionReason.ServerUnavailable);
    }

    private void ServeHttpRequest(HttpListenerContext context)
    {
        try
        {
            DispatchByHttpMethod(context);
        }
        catch (PayloadTooLargeException)
        {
            WriteRejection(context, EndpointRejectionReason.PayloadTooLarge);
        }
        catch (Exception exception)
        {
            global::Game.OperationFailures.Record("http.request", exception);
            WriteJsonResponse(context, HttpStatusCode.InternalServerError, "{}");
        }
        finally
        {
            Interlocked.Decrement(ref _requestsInProgress);
        }
    }

    private void DispatchByHttpMethod(HttpListenerContext context)
    {
        string path = context.Request.Url?.AbsolutePath ?? string.Empty;
        if (_routeHandler.CanHandle(path))
        {
            DispatchRoute(context, path);
            return;
        }

        var handler = _methodHandlers.GetValueOrDefault(context.Request.HttpMethod, RejectUnsupportedHttpMethod);
        handler(context);
    }

    private void DispatchRoute(HttpListenerContext context, string path)
    {
        string requestBody = context.Request.HasEntityBody
            ? ReadBoundedRequestBody(context)
            : string.Empty;
        AuthHttpRequest request = new(
            context.Request.HttpMethod,
            path,
            context.Request.Headers[AuthHttpRouteHandler.AuthorizationHeaderKey],
            requestBody,
            context.Request.Url?.Query);
        AuthHttpResponse response = _routeHandler
            .HandleAsync(request, CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        WriteResponse(context, response.StatusCode, response.JsonBody, response.ContentType, response.Headers);
    }

    private static void RejectUnsupportedHttpMethod(HttpListenerContext context)
    {
        WriteJsonResponse(context, HttpStatusCode.MethodNotAllowed, "{}");
    }

    private void RespondToGetRequest(HttpListenerContext context)
    {
        var query = context.Request.QueryString;
        var hasCommandParam = query[CommandNameFieldName] is not null || query[GameIdFieldName] is not null
            || query[RoutingKeyFieldName] is not null || query[CommandArgumentsFieldName] is not null
            || query[AuthTokenFieldName] is not null;

        if (hasCommandParam)
        {
            SubmitCommandFromQuery(context);
            return;
        }

        if (context.Request.HasEntityBody)
        {
            SubmitCommandFromBody(context);
            return;
        }

        WriteHealthStatus(context);
    }

    private void SubmitCommandFromQuery(HttpListenerContext context)
    {
        var query = context.Request.QueryString;
        var rawKey = query[RoutingKeyFieldName];
        var key = rawKey is null ? 0 : int.Parse(rawKey, NumberStyles.Integer, CultureInfo.InvariantCulture);
        using var argumentsDocument = JsonDocument.Parse(query[CommandArgumentsFieldName] ?? "{}");
        var payload = new Dictionary<string, object>
        {
            [RoutingKeyFieldName] = key,
            [GameIdFieldName] = query[GameIdFieldName] ?? string.Empty,
            [CommandNameFieldName] = query[CommandNameFieldName] ?? string.Empty,
            [AuthTokenFieldName] = query[AuthTokenFieldName] ?? string.Empty,
            [CommandArgumentsFieldName] = argumentsDocument.RootElement
        };

        var response = _endpoint.Accept(JsonSerializer.Serialize(payload));
        WriteEndpointResponse(context, response);
    }

    private static void WriteHealthStatus(HttpListenerContext context)
    {
        WriteJsonResponse(context, HttpStatusCode.OK, HealthStatusJson);
    }

    private void SubmitCommandFromBody(HttpListenerContext context)
    {
        var response = _endpoint.Accept(ReadBoundedRequestBody(context));
        WriteEndpointResponse(context, response);
    }

    private static string ReadBoundedRequestBody(HttpListenerContext context)
    {
        using var stream = context.Request.InputStream;
        const int limit = InboundMessageParser.MaxPayloadLengthBytes;
        var length = context.Request.ContentLength64;
        if (length > limit) throw new PayloadTooLargeException("Request body exceeds the accepted byte limit.", nameof(context));
        var capacity = length < 0 ? limit + 1 : (int)length;
        var bytes = new byte[capacity];
        var read = stream.ReadAtLeast(bytes, capacity, throwOnEndOfStream: false);
        if (read > limit) throw new PayloadTooLargeException("Request body exceeds the accepted byte limit.", nameof(context));
        using var body = new MemoryStream(bytes, 0, read, writable: false);
        using var reader = new StreamReader(body, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private void WriteRejection(HttpListenerContext context, EndpointRejectionReason reason) =>
        WriteEndpointResponse(context, new EndpointResponse(false, 0, reason));

    private void WriteEndpointResponse(HttpListenerContext context, EndpointResponse response)
    {
        var status = response.RejectionReason is { } reason
            ? RejectionStatusCodes.GetValueOrDefault(reason, HttpStatusCode.UnprocessableEntity)
            : HttpStatusCode.OK;

        WriteJsonResponse(context, status, JsonSerializer.Serialize(response, responseSerializerOptions));
    }

    private static void WriteJsonResponse(HttpListenerContext context, HttpStatusCode statusCode, string jsonResponse) =>
        WriteResponse(context, statusCode, jsonResponse, "application/json", null);

    private static void WriteResponse(
        HttpListenerContext context,
        HttpStatusCode statusCode,
        string responseBody,
        string contentType,
        IReadOnlyDictionary<string, string>? headers)
    {
        try
        {
            var responseBytes = Encoding.UTF8.GetBytes(responseBody);
            context.Response.StatusCode = (int)statusCode;
            context.Response.ContentType = contentType;
            context.Response.Headers["Cache-Control"] = "no-store";
            if (headers is not null)
            {
                Array.ForEach(headers.ToArray(), header => context.Response.Headers[header.Key] = header.Value);
            }
            context.Response.ContentLength64 = responseBytes.Length;
            context.Response.OutputStream.Write(responseBytes, 0, responseBytes.Length);
            context.Response.OutputStream.Flush();
        }
        catch (Exception exception)
        {
            global::Game.OperationFailures.Record("http.response.write", exception);
        }
        finally
        {
            try
            {
                context.Response.Close();
            }
            catch (Exception exception)
            {
                global::Game.OperationFailures.Record("http.response.close", exception);
            }
        }
    }
}
