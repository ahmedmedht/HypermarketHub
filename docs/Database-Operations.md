# Working with company and hosted databases

## Your first week on an existing project

Ask the team for the architecture/runbook, development environment, schema ownership, migration process and access procedure. Identify which database belongs to each service and which team owns production operations. You need a development connection, not automatically a production administrator password. Read existing migrations and tests before making changes.

A SQL Server **instance** is a running database engine; it can host multiple databases. A database holds schemas/tables/indexes. A server login authenticates to the instance and maps to database users with permissions. A connection string selects server, database, authentication and TLS behavior; EF Core uses it to connect. Your API code normally does not change when the server moves.

Typical separation:

| Environment | Data | Access | Changes |
|---|---|---|---|
| Local | Synthetic seed data | Developer-controlled | Experiment and test |
| Shared development | Synthetic or approved sanitized data | Team-scoped roles | Coordinated migrations |
| Staging | Representative sanitized data | Controlled application/release identities | Rehearse release and restore |
| Production | Real customer/business data | Least privilege, audited and time-limited | Reviewed deployment process |

Never download a company's production backup to a personal machine without an approved data-handling process. Never run this project's SQL test fixture on production, even if the connection works.

## An on-premises company server

You may connect through the office network or an approved VPN. Obtain the SQL host/FQDN, instance or TCP port, database name, authentication method, certificate requirements and allowed network path from the DBA/platform team. SSMS is a client for inspection and administration; the API connects independently using its own identity. Your SSMS login is not necessarily the application's login.

With Windows domain authentication, a deployed application should run under its approved service identity. It does not automatically inherit the developer's laptop account. SQL authentication uses a dedicated database login whose secret belongs in the approved secret store. Runtime accounts need only required data permissions; schema deployment uses a separate migration identity. db_owner and sa are not appropriate default application roles.

Example structure, with placeholders rather than actual secrets:

```text
Server=tcp:sql-dev.corp.example,1433;Database=HypermarketHub_Inventory;
Integrated Security=True;Encrypt=True;TrustServerCertificate=False
```

The certificate must be trusted and match the server name. The local sample's TrustServerCertificate=True bypasses certificate validation and is restricted to disposable/development setup. Do not copy it into production to hide a certificate error.

For ASP.NET Core, `ConnectionStrings__Database` maps to `ConnectionStrings:Database`. The nested environment-variable format is useful in containers. User Secrets can store development credentials outside source control, but User Secrets is not an encrypted production vault. Never put connection strings with passwords in committed appsettings, Postman collections, tickets or screenshots.

## A hosted database

The database can be a managed service such as Azure SQL Database or SQL Server running on a VM. A managed database reduces engine/backup administration, but you still own schema quality, permissions, queries, application recovery and restore verification. A VM gives more control and more patching/backup responsibility. This repository does not provision either automatically.

For a cloud deployment: choose the network topology first, keep the database behind private networking where possible, allow only the application and approved administrators, configure a valid TLS certificate, then assign one runtime identity per service. Do not expose SQL Server's port broadly to the internet. A backend may have public HTTPS endpoints while its database remains private.

Azure SQL with a supported managed identity can avoid stored SQL passwords. A typical SqlClient connection uses `Authentication=Active Directory Managed Identity;Encrypt=True`; an administrator must provision that identity as a database user and grant appropriate permissions. Local development may use an approved developer identity instead. This is an architectural deployment option, not a feature already exercised against a real cloud account here.

The current Database tool targets SQL Server instance-level CREATE DATABASE and SQL-login provisioning. **Do not run it unchanged against Azure SQL Database.** For managed database platforms, provision databases/identities through the platform deployment process, then adapt the migration runner to apply scripts within each pre-created database. Keep engine-specific deployment code separate from domain rules.

References: [SqlClient connection strings](https://learn.microsoft.com/en-us/sql/connect/ado-net/connection-string-syntax), [SqlClient Microsoft Entra authentication](https://learn.microsoft.com/en-us/sql/connect/ado-net/sql/azure-active-directory-authentication), [ASP.NET Core configuration](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration?view=aspnetcore-10.0).

## How to add a column safely

Suppose products need an optional ShelfLocation. First agree on maximum length, validation and backward compatibility. Add a nullable column in a new Inventory.003.sql migration, map the property in EF, update the request/response contract and add tests. Run all old migrations plus the new one on a fresh database. Also apply only the new migration to a restored/sanitized staging database at the previous version.

Use an expand-and-contract release for risky changes: add the new representation without removing the old one, deploy code that tolerates both, backfill in bounded batches, verify results, then remove the old representation in a later release. Renaming or dropping a live column in the same deployment can break old service instances during a rolling update. Do not edit an applied migration: the checksum ledger intentionally rejects that.

A migration is not automatically safe because it succeeds on an empty laptop database. Large tables, index creation, locks, transaction-log growth and concurrent traffic change the risk. Review execution plans and expected duration. Run one migration job at a time; the current runner is designed for serialized deployment, not concurrent migrators.

## Querying and troubleshooting

Begin with bounded read-only queries in the correct environment. Use WHERE, selected columns and TOP where appropriate. Do not run a broad UPDATE/DELETE as an exploratory step. Prefer parameterized SQL or EF LINQ; never concatenate a request value into SQL. The database deployment tool validates generated database identifiers separately because identifiers cannot be passed as ordinary SQL value parameters.

For a timeout, establish whether the API can resolve and reach the server, authenticate, validate TLS and open the selected database. Then inspect command timeouts, blocking, deadlocks and query plans with the DBA. Adding an index can improve reads while slowing writes and using storage. Measure the actual predicate/order pattern first. DbContext should be short-lived and not shared between concurrent tasks.

If two employees update the same product, the rowversion predicate makes one stale save fail with 409. Fetch the current product and reconsider the edit. Do not silently replace the submitted version and retry a human stock correction, because that can apply a decision to data the employee never saw.

## Backups, restoration and incidents

Define RPO (acceptable data loss) and RTO (acceptable recovery time) with the business. Choose backup/retention and point-in-time recovery accordingly. Encrypt backups, restrict access and test restoring to a separate environment. A successful backup job alone does not prove recoverability.

During an incident, capture the trace/order ID and timeline, check service and SQL health, inspect durable pending work, and coordinate with the on-call/DBA. Do not manually mark an order Confirmed or Cancelled to make the dashboard look normal: Inventory may disagree. Cross-service reconciliation needs a designed workflow and an audit trail.

Before release, verify secrets, private networking, TLS, database patching, backups/restore, migration rehearsal, runtime permissions, monitoring and capacity. These are concrete operations owned by the deployment team; no code template can guarantee them automatically.
