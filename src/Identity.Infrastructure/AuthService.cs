using System.Data;
using BuildingBlocks.Validation;
using System.Security.Cryptography;
using System.Text;
using BuildingBlocks.Core;
using Identity.Application;
using Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
namespace Identity.Infrastructure;

public sealed class AuthService(IdentityDb db, IPasswordHasher<Account> hasher, TokenIssuer tokens, TimeProvider? timeProvider = null) : IAuthService
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private static AccountView View(Account a) => new(a.Id, a.Email, a.DisplayName, a.Role, a.Active);
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public async Task<AccountView> Register(RegisterInput input, string role, CancellationToken ct)
    {
        InputValidation.Ensure(new RegisterInputValidator(), input);
        Credentials.Password(input.Password);
        var a = Account.Create(Credentials.Email(input.Email), input.DisplayName, role);
        a.SetPasswordHash(hasher.HashPassword(a, input.Password));
        db.Accounts.Add(a);
        db.SecurityEvents.Add(new SecurityEvent { AccountId = a.Id, Action = "AccountCreated" });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 }) { throw new RuleException(409, "Account could not be created."); }
        return View(a);
    }
    public async Task<TokenPair> Login(LoginInput input, CancellationToken ct)
    {
        InputValidation.Ensure(new LoginInputValidator(), input);
        var email = Credentials.Email(input.Email);
        Guard.Against(input.Password is null || input.Password.Length > 128, "Invalid credentials.", 401);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var a = await db.Accounts.SingleOrDefaultAsync(x => x.Email == email, ct);
        if (a is null)
        {
            // Similar CPU cost for unknown users, without storing a dummy account.
            hasher.HashPassword(Account.Create("dummy@example.invalid", "Dummy", Roles.Customer), input.Password!);
            throw new RuleException(401, "Invalid credentials.");
        }
        var verified = hasher.VerifyHashedPassword(a, a.PasswordHash, input.Password!);
        Guard.Against(!a.Active || a.IsLocked(clock.GetUtcNow()), "Invalid credentials.", 401);
        if (verified == PasswordVerificationResult.Failed)
        {
            a.RecordFailedLogin(clock.GetUtcNow());
            db.SecurityEvents.Add(new SecurityEvent { AccountId = a.Id, Action = "LoginFailed" });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            throw new RuleException(401, "Invalid credentials.");
        }
        a.RecordSuccessfulLogin(verified == PasswordVerificationResult.SuccessRehashNeeded ? hasher.HashPassword(a, input.Password!) : null);
        var pair = CreatePair(a);
        db.SecurityEvents.Add(new SecurityEvent { AccountId = a.Id, Action = "LoginSucceeded" });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return pair;
    }
    private TokenPair CreatePair(Account a, Guid? family = null)
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        db.RefreshSessions.Add(new RefreshSession { AccountId = a.Id, TokenHash = Hash(raw), FamilyId = family ?? Guid.NewGuid(), ExpiresAt = clock.GetUtcNow().AddDays(7) });
        return new TokenPair(tokens.Issue(a), raw);
    }
    public async Task<TokenPair> Refresh(string token, CancellationToken ct)
    {
        Guard.Against(string.IsNullOrWhiteSpace(token) || token.Length > 256, "Invalid refresh token.", 401);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var hash = Hash(token);
        var session = await db.RefreshSessions.SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        Guard.Against(session is null, "Invalid refresh token.", 401);
        if (session!.RevokedAt is not null)
        {
            await db.RefreshSessions.Where(x => x.FamilyId == session.FamilyId).ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.GetUtcNow()), ct);
            db.SecurityEvents.Add(new SecurityEvent { AccountId = session.AccountId, Action = "RefreshReplayDetected" });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            throw new RuleException(401, "Invalid refresh token.");
        }
        Guard.Against(session.ExpiresAt <= clock.GetUtcNow(), "Invalid refresh token.", 401);
        var a = await db.Accounts.SingleAsync(x => x.Id == session.AccountId, ct);
        Guard.Against(!a.Active, "Invalid refresh token.", 401);
        session.RevokedAt = clock.GetUtcNow();
        var pair = CreatePair(a, session.FamilyId);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return pair;
    }
    public async Task Logout(string token, CancellationToken ct)
    {
        Guard.Against(string.IsNullOrWhiteSpace(token) || token.Length > 256, "Invalid refresh token.");
        var hash = Hash(token);
        var session = await db.RefreshSessions.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (session is not null)
            await db.RefreshSessions.Where(x => x.FamilyId == session.FamilyId).ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.GetUtcNow()), ct);
    }
    public async Task<AccountView> Me(Guid id, CancellationToken ct) => View(await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Active, ct) ?? throw new RuleException(401, "Account is unavailable."));
    public async Task<IReadOnlyList<AccountView>> List(int page, CancellationToken ct)
    {
        Guard.Against(page is < 1 or > 10000, "Invalid page.");
        return (await db.Accounts.AsNoTracking().OrderBy(x => x.Email).Skip((page - 1) * 50).Take(50).ToListAsync(ct)).Select(View).ToList();
    }
    public async Task SetActive(Guid id, bool active, Guid actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var a = await db.Accounts.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new RuleException(404, "Account not found.");
        a.SetActive(active, actor);
        if (!active)
            await db.RefreshSessions.Where(x => x.AccountId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.GetUtcNow()), ct);
        db.SecurityEvents.Add(new SecurityEvent { AccountId = id, Action = active ? "AccountEnabled" : "AccountDisabled" });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
