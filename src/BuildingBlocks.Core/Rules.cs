namespace BuildingBlocks.Core;

public sealed class RuleException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public static class Guard
{
    public static void Against([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(true)] bool invalid, string message, int status = 400)
    {
        if (invalid)
            throw new RuleException(status, message);
    }

    public static string Text(string? value, int maximum, string field)
    {
        var result = value?.Trim() ?? "";
        Against(result.Length == 0 || result.Length > maximum, $"{field} must contain 1 to {maximum} characters.");
        return result;
    }
}

public static class Roles
{
    public const string Owner = "Owner";
    public const string Staff = "Staff";
    public const string Customer = "Customer";
}
