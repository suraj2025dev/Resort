namespace GodValley.Domain.Common;

/// <summary>Raised when a business rule is broken. The message is safe to show to users.</summary>
public class DomainException(string message) : Exception(message);

public static class Guard
{
    public static string NotEmpty(string? value, string name, int maxLength = 500)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new DomainException($"{name} is required.");
        value = value.Trim();
        if (value.Length > maxLength) throw new DomainException($"{name} must be at most {maxLength} characters.");
        return value;
    }

    public static string? Optional(string? value, string name, int maxLength = 2000)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        if (value.Length > maxLength) throw new DomainException($"{name} must be at most {maxLength} characters.");
        return value;
    }

    public static decimal NotNegative(decimal value, string name) =>
        value < 0 ? throw new DomainException($"{name} cannot be negative.") : value;

    public static int Positive(int value, string name) =>
        value <= 0 ? throw new DomainException($"{name} must be at least 1.") : value;

    public static int NotNegative(int value, string name) =>
        value < 0 ? throw new DomainException($"{name} cannot be negative.") : value;
}
