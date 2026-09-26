using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Identity.Domain;
using Microsoft.IdentityModel.Tokens;
namespace Identity.Infrastructure;

public sealed class TokenIssuer : IDisposable
{
    private readonly RSA rsa = RSA.Create();
    private readonly RsaSecurityKey key;
    public TokenIssuer(string privateKeyPath)
    {
        try
        {
            rsa.ImportFromPem(File.ReadAllText(privateKeyPath));
            if (rsa.KeySize < 2048)
                throw new InvalidOperationException("RSA keys must be at least 2048 bits.");
            // A global signature cache can retain an RSA owned by a disposed host.
            key = new RsaSecurityKey(rsa) { CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } };
        }
        catch { rsa.Dispose(); throw; }
    }
    public string Issue(Account account)
    {
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken("HypermarketHub.Identity", "HypermarketHub",
            [new Claim("sub", account.Id.ToString()), new Claim("role", account.Role), new Claim("jti", Guid.NewGuid().ToString())],
            now, now.AddMinutes(10), new SigningCredentials(key, SecurityAlgorithms.RsaSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
    public void Dispose() => rsa.Dispose();
}
