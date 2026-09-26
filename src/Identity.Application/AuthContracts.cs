using System.Net.Mail;
using BuildingBlocks.Core;
namespace Identity.Application;

public sealed record RegisterInput(string Email, string Password, string DisplayName);
public sealed record LoginInput(string Email, string Password);
public sealed record RefreshInput(string RefreshToken);
public sealed record AccountView(Guid Id, string Email, string DisplayName, string Role, bool Active);
public sealed record TokenPair(string AccessToken, string RefreshToken, int ExpiresIn = 600, string TokenType = "Bearer");

public interface IAuthService
{
    Task<AccountView> Register(RegisterInput input, string role, CancellationToken ct);
    Task<TokenPair> Login(LoginInput input, CancellationToken ct);
    Task<TokenPair> Refresh(string token, CancellationToken ct);
    Task Logout(string token, CancellationToken ct);
    Task<AccountView> Me(Guid id, CancellationToken ct);
    Task<IReadOnlyList<AccountView>> List(int page, CancellationToken ct);
    Task SetActive(Guid id, bool active, Guid actor, CancellationToken ct);
}

public static class Credentials
{
    public static string Email(string? input)
    {
        var email = Guard.Text(input, 254, "Email").ToLowerInvariant();
        Guard.Against(!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email, "Invalid email address.");
        return email;
    }
    public static void Password(string? password)
    {
        Guard.Against(password is null || password.Length is < 12 or > 128 || !password.Any(char.IsUpper)
            || !password.Any(char.IsLower) || !password.Any(char.IsDigit) || !password.Any(c => !char.IsLetterOrDigit(c)),
            "Password must be 12 to 128 characters and contain upper case, lower case, a digit and a symbol.");
    }
}
