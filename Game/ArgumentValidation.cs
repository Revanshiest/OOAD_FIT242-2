using System.Runtime.CompilerServices;

namespace Game;

internal static class ArgumentValidation
{
    public static void RequireNonBlank(string value, string message, [CallerArgumentExpression(nameof(value))] string? parameterName = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(message, parameterName);
        }
    }
}
