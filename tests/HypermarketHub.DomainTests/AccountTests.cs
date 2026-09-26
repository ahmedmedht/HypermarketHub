using BuildingBlocks.Core;
using Identity.Domain;
using Xunit;
namespace HypermarketHub.DomainTests;

[Trait("Category", "Unit")]
public sealed class AccountTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 26, 12, 0, 0, TimeSpan.Zero);
    private static Account Create(string role = Roles.Customer) => Account.Create("person@example.test", "Test Person", role);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public void Fewer_than_five_failures_do_not_lock(int count)
    {
        var account = Create();
        for (var i = 0; i < count; i++)
            account.RecordFailedLogin(Now);
        Assert.False(account.IsLocked(Now));
        Assert.Equal(count, account.FailedAttempts);
    }
    [Fact]
    public void Fifth_failure_locks_for_exactly_fifteen_minutes()
    {
        var account = Create();
        for (var i = 0; i < 5; i++)
            account.RecordFailedLogin(Now);
        Assert.Equal(0, account.FailedAttempts);
        Assert.Equal(Now.AddMinutes(15), account.LockedUntil);
        Assert.True(account.IsLocked(Now.AddMinutes(15).AddTicks(-1)));
        Assert.False(account.IsLocked(Now.AddMinutes(15)));
    }
    [Fact]
    public void Success_resets_failure_state_and_can_upgrade_hash()
    {
        var account = Create();
        account.SetPasswordHash("old-hash");
        for (var i = 0; i < 5; i++)
            account.RecordFailedLogin(Now);
        account.RecordSuccessfulLogin("upgraded-hash");
        Assert.Equal(0, account.FailedAttempts);
        Assert.Null(account.LockedUntil);
        Assert.Equal("upgraded-hash", account.PasswordHash);
    }
    [Fact]
    public void Success_without_rehash_preserves_existing_hash()
    {
        var account = Create();
        account.SetPasswordHash("existing-hash");
        account.RecordSuccessfulLogin();
        Assert.Equal("existing-hash", account.PasswordHash);
    }
    [Theory]
    [InlineData(Roles.Customer)]
    [InlineData(Roles.Staff)]
    public void Administration_can_disable_and_reenable_non_owners(string role)
    {
        var account = Create(role);
        var actor = Guid.NewGuid();
        account.SetActive(false, actor);
        Assert.False(account.Active);
        account.SetActive(true, actor);
        Assert.True(account.Active);
    }
    [Fact]
    public void Owner_and_self_disable_are_forbidden()
    {
        Assert.Throws<RuleException>(() => Create(Roles.Owner).SetActive(false, Guid.NewGuid()));
        var account = Create();
        Assert.Throws<RuleException>(() => account.SetActive(false, account.Id));
    }
    [Theory]
    [InlineData("Admin")]
    [InlineData("")]
    [InlineData("customer")]
    public void Unknown_roles_are_rejected(string role) => Assert.Throws<RuleException>(() => Create(role));
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Empty_hashes_are_rejected(string? hash) => Assert.Throws<RuleException>(() => Create().SetPasswordHash(hash!));
    [Fact]
    public void New_account_has_identity_and_safe_defaults()
    {
        var account = Create();
        Assert.NotEqual(Guid.Empty, account.Id);
        Assert.Equal("person@example.test", account.Email);
        Assert.Equal("Test Person", account.DisplayName);
        Assert.Equal(Roles.Customer, account.Role);
        Assert.True(account.Active);
        Assert.Equal(0, account.FailedAttempts);
        Assert.Null(account.LockedUntil);
    }
}
