# Security model

This repository is a security-conscious reference implementation. It has not undergone an independent penetration test and cannot promise the absence of vulnerabilities.

## Controls implemented

| Threat | Control |
|---|---|
| Password database leak | ASP.NET Core PasswordHasher, per-password salts, PBKDF2 with 210,000 iterations; passwords never stored in plaintext |
| Access token forgery | RSA 3072-bit keys, RS256 allowlist, validated issuer/audience/signature/expiry, 10-minute access token |
| Refresh token theft/replay | 48 random bytes, SHA-256 hash in SQL, single-use rotation and family revocation on reuse |
| Brute force | Five failed attempts cause a 15-minute account lock; authentication and global request limits |
| Self-promotion | Registration DTO excludes roles; public registration hardcodes Customer; Owner bootstrap is offline |
| Broken object authorization | Customer ID always comes from validated sub; order access checks ownership; other users' objects return 404 |
| SQL injection | EF parameterization; migration identifiers use a strict allowlist; migration values are parameterized/escaped |
| Overselling | Atomic multi-product reservation in a serializable transaction; nonnegative stock constraint |
| Duplicate purchase | Per-customer idempotency key, request hash and database uniqueness |
| Lost updates | SQL rowversion and explicit version comparison for product writes |
| Overposting | Explicit request records; no endpoint binds an Account or Order entity |
| Accidental leakage | Generic server failures, no password/token/body logging, no credentials in committed configuration |
| Resource exhaustion | 64 KiB request body limit, bounded pages/search/cart/quantities and per-IP rate limits |
| Service impersonation | Random service credential, constant-time hash comparison; production requires TLS |
| Privileged containers | Non-root API images, read-only root filesystems, dropped capabilities and no-new-privileges |

## Important limitations

- Basic authentication/authorization in this requirement is implemented as essential account login plus JWT bearer authorization. HTTP `Authorization: Basic` is not enabled. A browser frontend would need its own safe token storage strategy.
- Logout, account disable and refresh replay revoke refresh sessions. Already-issued JWTs can remain valid for up to ten minutes plus fifteen seconds. Use an external OIDC provider, token introspection or a shared denylist if immediate revocation is a business requirement.
- Local HTTP and `TrustServerCertificate=True` are development settings. Production must use trusted HTTPS certificates for the APIs and SQL Server certificate validation. Configure HTTPS directly at Kestrel; reverse-proxy TLS termination needs explicitly trusted forwarded-header configuration before the scheme check. It is not configured automatically.
- Rate limiting is per process. Scale-out requires an edge/shared limiter; NAT users share a bucket. No blanket trust of X-Forwarded-For is configured.
- Forwarded headers are disabled by default. Set explicit `ReverseProxy__KnownProxies__0` (and subsequent indexes) only to actual trusted proxy IP addresses; the middleware processes one hop. The edge must restrict direct application access and replace untrusted forwarding headers. Never use a broad allow-all proxy configuration.
- Request DTOs use FluentValidation for field errors and null/duplicate/boundary checks. Domain guards and selected SQL constraints remain independent defenses. Security and trace headers are attached at response-start time, including exception responses.
- Staff is a trusted operational role and can modify products and all orders. Approval workflows, MFA, anomaly alerts and fine-grained branch permissions are future additions.
- Internal APIs need private-network/ingress isolation as well as the service credential. Do not route `/internal/*` through a public gateway. The local container exposes these paths on loopback for development testing.
- Password reset, email verification and self-service password change are not implemented. Identity here demonstrates the mechanics; use a reviewed identity provider for a production rollout.
- Audit tables are application records, not immutable forensic storage. They record target identifiers and action names; stock adjustments record the acting employee. Identity administration and order events do not currently have full actor/IP attribution.
- Retention jobs, refresh-session cleanup, key rollover with overlapping key IDs, load/soak tests and automated backup restore exercises remain deployment work.
- A client can submit multiple valid orders with different idempotency keys. Fraud limits, payment validation and reservation expiry policies are business features that must be defined before public commerce use.

## Before real deployment

Patch the .NET runtime, SQL Server, container base images and NuGet dependencies. During this delivery the local SQL Server reported SQL Server 2022 RTM 16.0.1000.6; update it before using it for real customer data. The Docker environment uses Developer Edition, which is for development/testing rather than licensed production use.

Keep private signing keys and database passwords in a secret manager, rotate the service credential, restrict database rights, isolate administrative migration credentials, and add monitoring for authentication abuse and old pending orders. Protect backups and logs and define their retention. Restrict client origins explicitly if a frontend is introduced; this API currently sends no permissive CORS configuration.

Run `dotnet list package --vulnerable --include-transitive` and review advisories regularly. A clean advisory scan is a point-in-time check of known package issues, not proof of application security.

## Secrets and reporting

Never commit `.local/`, `.secrets/`, `.env`, Newman JSON reports, or a populated Postman environment. A private GitHub repository is not a secret vault. If a secret is exposed, revoke/rotate it immediately before considering Git history cleanup.

For a private repository, report suspected vulnerabilities directly to the repository owner with a minimal reproducible example and avoid placing tokens, credentials or personal information in issues.
