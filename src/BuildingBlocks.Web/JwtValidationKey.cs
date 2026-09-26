using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace BuildingBlocks.Web;

public sealed class JwtValidationKey : IDisposable
{
    private readonly RSA rsa = RSA.Create();
    public RsaSecurityKey Key { get; }

    public JwtValidationKey(string path)
    {
        try
        {
            rsa.ImportFromPem(File.ReadAllText(path));
            if (rsa.KeySize < 2048)
                throw new InvalidOperationException("RSA keys must be at least 2048 bits.");
            Key = new RsaSecurityKey(rsa) { CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } };
        }
        catch { rsa.Dispose(); throw; }
    }
    public void Dispose() => rsa.Dispose();
}
