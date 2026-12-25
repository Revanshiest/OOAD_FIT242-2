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
    private readonly IAuthHttpRequestHandler _authRequestHandler;
    private readonly HttpListener _listener = new();
    private readonly Dictionary<string, Action<HttpListenerContext>> _methodHandlers;
    private readonly object _lifecycle = new();
    private Thread? _acceptLoopThread;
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
        : this(endpoint, port, new NullAuthHttpRequestHandler(), "127.0.0.1")
    {
    }

    public HttpListenerEndpointAdapter(IEndpoint endpoint, int port, IAuthHttpRequestHandler authRequestHandler)
        : this(endpoint, port, authRequestHandler, "127.0.0.1")
    {
    }

    public HttpListenerEndpointAdapter(
        IEndpoint endpoint,
        int port,
        IAuthHttpRequestHandler authRequestHandler,
        string bindAddress)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(authRequestHandler);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1, nameof(port));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, MaximumPortNumber, nameof(port));
        string normalizedHost = ValidateBindAddress(bindAddress);

        _endpoint = endpoint;
        _authRequestHandler = authRequestHandler;
        Port = port;
        BindAddress = normalizedHost;
        _listener.Prefixes.Add($"http://{normalizedHost}:{port}/");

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
            if (_acceptLoopThread is not null)
            {
                return;
            }

            _listener.Start();
            _acceptLoopThread = new Thread(AcceptLoop)
            {
                IsBackground = true,
                Name = $"endpoint-http-{Port}"
            };
            _acceptLoopThread.Start();
        }
    }

    public void Stop()
    {
        Thread? listenerThread;
        lock (_lifecycle)
        {
            if (Interlocked.Exchange(ref _isStopped, 1) == 0)
            {
                _listener.Close();
            }

            listenerThread = _acceptLoopThread;
        }

        listenerThread?.Join();
    }

    public void Dispose()
    {
        Stop();
    }

    private void AcceptLoop()
    {
        while (!IsStopped && _listener.IsListening)
        {
            try
            {
                var context = _listener.GetContext();
                ScheduleRequest(context);
            }
            catch (Exception exception) when (IsStopped && exception is HttpListenerException or ObjectDisposedException)
            {
                return;
            }
            catch (Exception exception)
            {
                global::Game.OperationFailures.Record("http.accept", exception);
                return;
            }
        }
    }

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
        catch (Exception exception) when (exception is JsonException or FormatException or OverflowException)
        {
            WriteRejection(context, EndpointRejectionReason.MalformedMessage);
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
        if (_authRequestHandler.CanHandle(path))
        {
            DispatchAuthRequest(context, path);
            return;
        }

        var handler = _methodHandlers.GetValueOrDefault(context.Request.HttpMethod, RejectUnsupportedHttpMethod);
        handler(context);
    }

    private void DispatchAuthRequest(HttpListenerContext context, string path)
    {
        string requestBody = context.Request.HasEntityBody
            ? ReadBoundedRequestBody(context)
            : string.Empty;
        AuthHttpRequest authRequest = new(
            context.Request.HttpMethod,
            path,
            context.Request.Headers[AuthHttpRouteHandler.AuthorizationHeaderKey],
            requestBody,
            context.Request.Url?.Query);
        AuthHttpResponse authResponse = _authRequestHandler
            .HandleAsync(authRequest, CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        WriteResponse(context, authResponse.StatusCode, authResponse.JsonBody, authResponse.ContentType, authResponse.Headers);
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
        using var body = new MemoryStream();
        var remaining = InboundMessageParser.MaxPayloadLengthBytes + 1;
        Span<byte> buffer = stackalloc byte[4096];
        while (remaining > 0)
        {
            var bytesRead = stream.Read(buffer[..Math.Min(buffer.Length, remaining)]);
            if (bytesRead == 0)
            {
                break;
            }

            body.Write(buffer[..bytesRead]);
            remaining -= bytesRead;
        }

        if (remaining == 0)
        {
            throw new PayloadTooLargeException("Request body exceeds the accepted byte limit.", nameof(context));
        }

        body.Position = 0;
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
                foreach (var header in headers)
                {
                    context.Response.Headers[header.Key] = header.Value;
                }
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
