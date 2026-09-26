# Private GitHub repository and CV

## Upload safely

Copy only the HypermarketHub project into a dedicated folder outside any unrelated parent Git repository, or initialize this project as its own repository. The ZIP supplied with the delivery excludes local secrets, build outputs and test reports. A private repository controls visibility, but secrets still do not belong in it.

Create an empty private repository called HypermarketHub on GitHub without generating a README. From the project root:

```powershell
git init
git branch -M main
git status --short
git check-ignore .local/config.json .secrets/private.pem .env
git add .
git diff --cached --stat
git diff --cached --name-only
git commit -m "Build hypermarket backend with .NET 10 microservices"
git remote add origin https://github.com/YOUR_USERNAME/HypermarketHub.git
git push -u origin main
```

Before committing, inspect the staged filenames and ensure `.local`, `.secrets`, `.env`, populated Postman environments and test outputs are absent. `git check-ignore` only prints paths matched by ignore rules; it is not a complete secret scanner. Never paste your GitHub password or token into the remote URL. Authenticate using Git Credential Manager or GitHub CLI.

The CI test database password in the workflow is a public, disposable test value for a temporary runner. It must never be reused on a real server. Runtime secrets remain outside the repository. Enable branch protection, require CI, and review dependency updates. GitHub Actions execution is verified only after the first push; local tests do not prove a hosted workflow ran.

For future updates:

```powershell
git checkout -b feature/your-feature
# Edit, test, then inspect changes.
git add .
git commit -m "Describe the concrete change"
git push -u origin feature/your-feature
```

Open a pull request in GitHub and review its checks. For a private portfolio, grant a reviewer access or share a sanitized architecture/README extract. Do not provide your account credentials. Confirm you are permitted to show any real client work.

## Truthful CV wording

Until this has been delivered to a real client, list it under **Projects** as an independent portfolio project. Do not describe a demonstration as paid freelance employment. If it later becomes an actual client engagement, use the freelance wording below and add only verified dates and outcomes.

### Portfolio version

**HypermarketHub | Independent Backend Project**

**.NET 10, ASP.NET Core, EF Core, SQL Server, Docker, xUnit, Postman, Serilog**

- Developed three independently hosted backend services for hypermarket identity, inventory and order workflows using Clean Architecture.
- Implemented Owner, Staff and Customer authorization, RSA signed JWTs, rotating refresh sessions, account lockout and object ownership checks.
- Designed atomic stock reservations and a persisted order coordinator with idempotent recovery, cancellation compensation and optimistic concurrency.
- Added real SQL Server integration tests, automated Postman scenarios, versioned SQL migrations, an ERD and operational documentation.

### Real freelance engagement version

**Freelance .NET Backend Developer | Hypermarket Management System | [Actual dates]**

Designed and delivered a .NET 10 backend for a hypermarket client, covering product stock, role-based access and recoverable order processing across three services. Added automated tests, deployment scripts and handover documentation.

Use this wording only after a real engagement. Do not claim a live deployment, paying customer, performance gain, security certification or revenue impact without evidence. Replace the generic statement with the client's actual scope and measured results when available.

## Interview demonstration

Explain one feature end to end: the API accepts a checkout with a UUID idempotency key, Application validates it, Domain creates a Pending order, EF commits it, and the worker reserves stock through Inventory. Demonstrate a duplicate request returning the same order and another Customer receiving 404. Then explain the crash window between the Inventory commit and the Sales commit and how the reservation ID closes that window on retry.

Be ready to discuss tradeoffs: three services cost more to operate than one monolith; JWT revocation has a delay; serializable transactions trade throughput for consistency; polling is simple but needs monitoring; and the project does not implement payment processing or complete enterprise identity lifecycle features.
