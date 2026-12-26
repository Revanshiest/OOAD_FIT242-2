using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace GameWeb;

public sealed record ServerOptions(
    string BindAddress,
    int Port,
    int WorkerCount,
    string WebRootDirectory)
{
    public const string DefaultBindAddress = "127.0.0.1";
    public const int DefaultPort = 8080;

    public static ServerOptions Parse(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        string bindAddress = FindArgumentValue(arguments, "--lan") ?? DefaultBindAddress;
        string normalizedBindAddress = ValidateBindAddress(bindAddress);
        int port = ParsePositiveInt(FindArgumentValue(arguments, "--port"), DefaultPort, 65535, "--port");
        int defaultWorkers = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);
        int workerCount = ParsePositiveInt(FindArgumentValue(arguments, "--workers"), defaultWorkers, 16, "--workers");
        string webRoot = FindArgumentValue(arguments, "--web-root")
            ?? Path.Combine(AppContext.BaseDirectory, "web");

        return new ServerOptions(normalizedBindAddress, port, workerCount, webRoot);
    }

    private static string? FindArgumentValue(string[] arguments, string optionName) =>
        Enumerable.Range(0, Math.Max(0, arguments.Length - 1))
            .Where(index => string.Equals(arguments[index], optionName, StringComparison.OrdinalIgnoreCase))
            .Select(index => arguments[index + 1])
            .FirstOrDefault();

    private static int ParsePositiveInt(string? rawValue, int fallbackValue, int maxValue, string optionName)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return fallbackValue;
        }

        return int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedValue)
            && parsedValue >= 1
            && parsedValue <= maxValue
                ? parsedValue
                : throw new ArgumentException($"Option '{optionName}' must be an integer between 1 and {maxValue}.");
    }

    private static string ValidateBindAddress(string rawAddress)
    {
        string trimmed = rawAddress.Trim();
        if (string.Equals(trimmed, DefaultBindAddress, StringComparison.Ordinal)
            || string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return IPAddress.TryParse(trimmed, out IPAddress? address)
            && address.AddressFamily == AddressFamily.InterNetwork
                ? address.ToString()
                : throw new ArgumentException("Option '--lan' requires a valid IPv4 address.");
    }
}
