using BuildingBlocks.Core;
namespace Identity.Domain;

public sealed class Account
{
    private Account() { }
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Email { get; private set; } = "";
    public string DisplayName { get; private set; } = "";
    public string PasswordHash { get; private set; } = "";
    public string Role { get; private set; } = Roles.Customer;
    public bool Active { get; private set; } = true;
    public int FailedAttempts { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public byte[] Version { get; private set; } = [];

    public static Account Create(string email, string displayName, string role)
    {
        Guard.Against(role is not (Roles.Owner or Roles.Staff or Roles.Customer), "Invalid role.");
        return new Account { Email = Guard.Text(email, 254, "Email"), DisplayName = Guard.Text(displayName, 100, "Display name"), Role = role };
    }
    public bool IsLocked(DateTimeOffset now) => LockedUntil > now;
    public void SetPasswordHash(string hash) => PasswordHash = Guard.Text(hash, 512, "Password hash");
    public void RecordFailedLogin(DateTimeOffset now)
    {
        FailedAttempts++;
        if (FailedAttempts >= 5)
        { LockedUntil = now.AddMinutes(15); FailedAttempts = 0; }
    }
    public void RecordSuccessfulLogin(string? rehashedPassword = null)
    {
        FailedAttempts = 0;
        LockedUntil = null;
        if (rehashedPassword is not null)
            SetPasswordHash(rehashedPassword);
    }
    public void SetActive(bool active, Guid actor)
    {
        Guard.Against(Role == Roles.Owner || Id == actor, "Owner accounts cannot be disabled through this API.", 409);
        Active = active;
    }
}
public sealed class RefreshSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public Guid FamilyId { get; set; } = Guid.NewGuid();
    public string TokenHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}
public sealed class SecurityEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public string Action { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
