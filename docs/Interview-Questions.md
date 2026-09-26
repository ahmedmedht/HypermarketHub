# HypermarketHub Interview Workbook

80 project-specific questions with model answers and practical follow-ups. This is a broad preparation bank, not a prediction of every question an interviewer may ask. Read the source, explain tradeoffs in your own words and demonstrate behavior with tests. Describe the project as personal work unless a real client commissioned it.

## 01 - Explain the product

### 1. What did you build?
HypermarketHub is a .NET 10 backend for packaged hypermarket products sold in whole units. Identity manages accounts and sessions, Inventory owns products and stock, and Sales coordinates orders, cancellation and fulfillment. Each service has its own SQL Server database. The central engineering problem is preserving stock correctness while requests repeat or a service fails after another service commits.

### 2. Give a two-minute architecture walkthrough.
Start with a customer logging into Identity and receiving a signed JWT. They browse Inventory and send Sales a cart with a maximum accepted total and an idempotency key. Sales persists a pending order before contacting Inventory. A worker reserves stock and saves the trusted price snapshot. Later cancellation restores stock, while fulfillment finalizes the reservation. Draw the three databases and explain that no service joins another service's tables.

### 3. What is deliberately outside the project?
There are no card payments, tax calculations, supplier invoices, weighted goods, expiry batches, refunds or point-of-sale cash reconciliation. Fulfilled represents the staff workflow committing to handover, not evidence that a payment provider captured money. A clear boundary is stronger than claiming this reference project is an entire production ERP.

### 4. Which improvement can you defend with evidence?
Validation and security tests exposed two real defects: cryptographic signature providers retained disposed RSA instances across host lifetimes, and exception responses lost trace headers. The fixes control RSA ownership/cache lifetime and apply headers at response-start time. Show the tests and explain the observed failure before discussing tools. A concrete defect-and-regression story is more convincing than a list of package names.

## 02 - Architecture decisions

### 5. What is Clean Architecture here?
Domain owns invariants and transitions; Application coordinates use cases through interfaces; Infrastructure implements SQL/HTTP/cryptographic adapters; API composes dependencies and exposes HTTP. Dependency direction matters more than folder names. Inventory business orchestration was moved from InventoryStore to InventoryService so the EF adapter no longer decides stock workflow policy. Identity AuthService remains a documented pragmatic infrastructure orchestration boundary.

### 6. Explain dependency inversion with a real class.
OrderService depends on IOrderStore defined in Application. OrderStore in Infrastructure implements it with EF Core. The high-level use case defines what it needs rather than importing the database adapter. Tests supply a handwritten store. This does not mean every class needs an interface; an interface is useful where there is a meaningful boundary or alternative behavior.

### 7. Why microservices rather than a monolith?
The learning requirement includes independent services and distributed failure recovery. The boundaries also follow data ownership. The cost is multiple deployments, network failures, configuration and eventual consistency. For a small real hypermarket team, a modular monolith might be cheaper to operate. I would choose based on organizational boundaries and measured needs, not assume microservices automatically improve performance.

### 8. Why no generic repository or mediator everywhere?
The interfaces expose operations the application actually needs, such as finding a reservation or saving an order. A generic IQueryable repository can leak EF query behavior into the inner layers, while a mediator would add dispatch machinery to a small system. Either can be useful in a larger context, but should solve an observed problem. Show how cancellation remains easy to trace without either abstraction.

## 03 - C# and .NET

### 9. What is the difference between the SDK, runtime and target framework?
The SDK contains the compiler, CLI and build tooling. The runtime executes built applications. net10.0 is the target framework selected by the projects; global.json selects SDK 10.0.401 for reproducible development. Installing only .NET 9 does not satisfy this SDK pin. The multi-stage Docker build uses an SDK image to compile and a smaller ASP.NET runtime image to execute.

### 10. Why async/await for SQL and HTTP?
Await allows the request's thread to be released while asynchronous I/O waits. It does not make a database query execute faster and does not mean every operation uses a new thread. Avoid .Result and .Wait in request paths. Pass CancellationToken to downstream I/O. Do not call concurrent operations on one DbContext; concurrency tests intentionally create separate contexts.

### 11. Why decimal for prices?
Prices are bounded decimal values with two fractional digits and SQL decimal(18,2) storage. Decimal represents the project's monetary arithmetic more appropriately than binary float/double. It does not solve tax allocation, currency conversion or rounding policy automatically. The property test checks quantity-times-unit-price totals across generated inputs; EGP and whole units are explicit business assumptions.

### 12. Where do records, private setters and IDisposable help?
Records make request/response values concise. Private setters force Account, Product and Order changes through named domain operations. IDisposable/IAsyncDisposable manage RSA instances and database transactions deterministically. A container-created disposable singleton is owned by DI; an externally constructed instance registered with AddSingleton(instance) is not automatically the same ownership promise. Explain who creates and who disposes every scarce resource.

## 04 - Dependency injection and lifetime

### 13. Explain transient, scoped and singleton.
A transient is created per resolution, a scoped instance is shared within a scope, and a singleton belongs to the container lifetime. DbContext and application adapters are scoped so one request/use case has a bounded tracking unit. RSA token services are long-lived and explicitly disposed. A singleton must not capture a scoped DbContext; the background worker creates a new scope for each order.

### 14. Why use IHttpClientFactory?
The Sales host configures a typed InventoryClient, base URL, service credential and timeout. Factory-managed handlers support connection reuse and avoid the common pattern of creating a fresh network handler for every call. The adapter translates only Inventory's conflict response into a business rejection; authentication failures and server errors remain failures so the durable workflow can retry and operators can investigate.

### 15. What was the RSA cache issue?
Several test hosts used the same key material but owned different RSA objects. A shared signature-provider cache could retain an object from a disposed issuer. The new keys use a CryptoProviderFactory with caching disabled, and DI factory ownership disposes their RSA at host shutdown. This trades some provider creation cost for clear lifetime safety; measure before introducing a more complex per-host cache.

### 16. Why inject TimeProvider?
Time-dependent logic is easier to test when time is explicit. Authentication receives an optional TimeProvider and retry scheduling takes a timestamp plus a jitter value. Tests can check exact lockout boundaries without sleeping. Not every timestamp in this repository has been converted: audit timestamps and token issuance still use system UTC. A further refactor should be justified by tests that need deterministic time.

## 05 - HTTP API design

### 17. Why return 202 from checkout?
The request was durably accepted, but the inventory decision has not completed. Returning 200 with a successful-sale claim would misrepresent the workflow. The response includes the order and a Location for polling. The client must handle Pending, Confirmed, Rejected and subsequent lifecycle states. A network timeout after submission should be retried with the same idempotency key and body.

### 18. Explain 400, 401, 403, 404 and 409.
400 is invalid request data; 401 means valid authentication is missing; 403 means the authenticated role is not allowed; 404 is absent or deliberately hidden cross-customer data; 409 is a state/version/idempotency conflict. Returning 404 for another customer's order reduces object-existence disclosure. A stale rowversion requires fetching current data and reconsidering the edit, not blindly replaying it.

### 19. What do ProblemDetails and trace IDs provide?
ProblemDetails gives a consistent machine-readable error shape. Validation errors include a dictionary of field names and messages. Unexpected errors expose a generic message. The same trace ID appears in the body/header and structured logs, helping locate an incident without sending stack traces or credentials to the caller. Tests verify headers survive exception handling.

### 20. Is API versioning just adding v1 to a URL?
The path creates a version namespace, but compatibility still needs policy. Removing a field, changing meaning or altering authorization can break clients. Prefer additive changes, document deprecations, maintain consumer/provider tests and coordinate releases. The project has v1 routes and wire-contract tests; it does not claim a full version-governance platform or automated OpenAPI compatibility service.

## 06 - Validation and domain rules

### 21. Why both FluentValidation and domain guards?
Request validators provide useful field errors for malformed input before orchestration: missing text, bad rowversion, duplicate items and null children. Domain guards protect invariants regardless of the caller. SQL constraints provide another barrier for selected persisted values. These layers serve different purposes; they should agree rather than assume one is enough for every entry point.

### 22. What happens when items contains null?
The request validator rejects the null child and returns 400. It must not dereference ProductId before validating the element. A dedicated regression test covers this because nullable annotations do not prevent a JSON client from sending null at runtime. Explain the difference between compiler assistance and validation at an untrusted boundary.

### 23. How do you prevent over-posting?
HTTP inputs use explicit request records rather than binding database entities. Public registration does not accept a trusted Role; the endpoint explicitly passes Customer even if an extra role field appears in JSON. Checkout derives the customer ID from the verified token, and prices come from Inventory. Avoid using a client-supplied AccountId or Total as authority.

### 24. Where should a new business rule go?
First identify whether it is input shape, a domain invariant, orchestration policy or persistence behavior. A stock non-negativity rule belongs in Product and SQL defense in depth; a stock receipt needing compensation capacity belongs in InventoryService; JSON error formatting belongs at the web boundary. Write a behavior-focused test at the closest useful layer, then an integration check if database behavior matters.

## 07 - Authentication

### 25. How are passwords stored?
ASP.NET Core Identity PasswordHasher uses a salted, versioned password-hash format; this project configures 210,000 PBKDF2 iterations. Passwords are never reversibly encrypted for later retrieval. Login verifies the encoded hash and can replace an outdated hash after successful verification. The iteration setting must be benchmarked and revisited with security guidance and deployment capacity.

### 26. Why RSA-signed JWTs?
Identity holds the private key and signs access tokens. Inventory and Sales need only the public key to verify them. Validation checks algorithm, issuer, audience, expiry and signature. JWT signing does not encrypt claims, so do not put secrets in them. The access token lasts ten minutes with fifteen seconds of clock tolerance; synchronized server clocks matter.

### 27. How do refresh tokens and replay detection work?
A high-entropy random token is returned once and only its SHA-256 hash is stored. Refresh consumes the current session and creates a replacement in the same family. Reusing a revoked token revokes that family. Unlike human passwords, these tokens have enough random entropy for a fast digest. Concurrent refresh requests still need a client policy because replay detection can invalidate a competing refresh.

### 28. Does logout immediately invalidate every JWT?
No. Logout revokes refresh sessions, while a stateless access token can remain valid until expiration. Account disable has the same limitation on other services' already-issued tokens. Immediate revocation would need introspection, a shared denylist or another identity architecture. Explain this honestly rather than claiming a database Active flag is checked by every service on every request.

## 08 - Authorization and trust boundaries

### 29. What can Owner, Staff and Customer do?
Customer browses products and manages their own orders. Staff operates products, stock and fulfillment and can view operational orders. Owner additionally administers staff/accounts. Public requests cannot create an Owner. Role checks are coarse-grained; order ownership is a separate object-level check. A valid Customer token must not grant access to another customer's order.

### 30. How are internal endpoints protected?
Sales sends a generated service credential to Inventory, which compares fixed-size hashes in constant time. Both services reject weak/placeholder configuration at startup. Production also needs private routing and TLS; a header secret alone is not a complete network boundary. A future mTLS or workload-identity design would improve rotation and identity management, but is not implemented here.

### 31. Why not trust X-Forwarded-For from everyone?
A caller can forge that header. If blindly used as the rate-limit identity, an attacker can invent a new IP each request. Forwarded headers are disabled by default and only accepted from explicitly configured proxy addresses with one-hop processing. A production test confirms spoofed HTTPS headers cannot bypass the application's scheme requirement when no proxy is trusted.

### 32. What security limitations remain?
There is no MFA, password reset, email verification, key rollover, immediate access-token revocation, distributed rate limiter or independent penetration assessment. Local HTTP and self-signed SQL trust are development choices. Code review, dependency scans and regression tests reduce known risks; they cannot guarantee absence of vulnerabilities. Discuss a prioritized deployment plan rather than making an absolute security claim.

## 09 - SQL Server and EF Core

### 33. What does DbContext do?
It is a unit of work and identity/change-tracking map around EF operations. Tracked entity changes become SQL during SaveChanges. Read-only queries use AsNoTracking where appropriate. It is not thread-safe, and keeping one forever causes stale state and memory growth. Each service has its own context and connection configuration, with no cross-service entity navigation.

### 34. Why use rowversion?
SQL Server updates rowversion when a row changes. The employee sends the version they read; EF uses the expected version in the write predicate. If another writer changed the product, the update affects no row and becomes a concurrency conflict. rowversion is an opaque binary concurrency token, not a timestamp or client-editable counter. It complements rather than replaces transaction isolation.

### 35. Which indexes matter here?
Unique indexes protect email, barcode and customer/idempotency-key uniqueness. Order status/next-attempt indexing supports worker polling; product and movement indexes support common lookups. Index choice should follow predicates, ordering and observed plans. More indexes are not always better: every write maintains them and they consume storage. Production cardinality and traffic can differ from sample data.

### 36. Can EF Core prevent all SQL injection?
Parameterized LINQ and interpolated SQL APIs handle values safely when used correctly. Raw string concatenation can still be unsafe, and SQL identifiers require separate validation rather than ordinary value parameters. The migration tool validates generated database names. Stored procedures are not automatically safe if they build dynamic SQL from untrusted input. Review the actual query construction, not only the ORM brand.

## 10 - Transactions and concurrency

### 37. How do you stop two customers buying the last item?
Inventory reserves stock inside a serializable SQL transaction. It reads and adjusts the relevant product rows and saves reservation data atomically. Constraints reject invalid stock, and retries use the same order identifier. The concurrency test races six independent contexts for one unit and asserts exactly one success and zero remaining stock. The design permits retryable losers rather than pretending every request succeeds.

### 38. Does serializable mean deadlocks cannot happen?
No. Serializable prevents certain anomalies but can increase blocking and deadlocks. Sorting product access reduces one lock-order risk; other row/index/range-lock interactions remain. SQL chooses a victim and rolls its transaction back. The caller must recognize the failure and retry the complete idempotent operation, not resume halfway inside the failed transaction.

### 39. Why not just EnableRetryOnFailure everywhere?
Explicit user transactions need to be executed as a whole within a compatible execution strategy. Retrying individual statements can break transaction semantics, and retrying non-idempotent remote effects can duplicate work. This project relies on a durable Sales retry around stable Inventory operations. An automatic EF retry policy requires careful transaction wrapping and commit-ambiguity tests, not a one-line performance fix.

### 40. How do you test an atomic rollback?
Create two products where the first has stock and the second cannot satisfy the cart. Attempt the multi-product reservation, expect failure, then read through a fresh DbContext. The first product must retain its original stock. Fresh context matters because a tracked in-memory entity may reflect changes that never committed. This is why a real SQL test is necessary.

## 11 - Distributed consistency

### 41. Why no transaction across Sales and Inventory?
The services own separate databases and communicate over HTTP. Holding a database transaction open across network calls couples availability and cannot provide ordinary local ACID guarantees over the entire workflow. Instead Sales persists intent and Inventory offers repeatable effects. Compensation and recovery make intermediate states explicit. This is a small saga-like workflow, not a hidden distributed transaction.

### 42. What if Inventory commits and Sales crashes?
Sales still has a Pending order. On restart its worker repeats the reservation using Order.Id. Inventory finds the existing reservation and returns the same price lines without deducting stock again. Sales then records confirmation. A SQL-backed recovery test reproduces exactly this window. Durable identifiers and stored results solve the ambiguity; a simple HTTP retry alone would not.

### 43. Why is a cancellation tombstone necessary?
A cancellation can arrive before an earlier reservation attempt finishes or begins. If releasing an unknown ID did nothing, a delayed reserve could later deduct stock for a cancelled order. Inventory stores a released reservation marker even when no stock was reserved yet. Later reserve requests with that ID fail. The marker is a causal fence, not just an audit message.

### 44. What is the fulfillment fence?
Sales first persists FulfillmentPending. Inventory finalizes the reservation, after which release is forbidden, and Sales finally records Fulfilled. A crash between those steps can safely retry finalization. This prevents a late cancellation from restoring stock already committed to handover. Refunds after fulfillment need a distinct returns workflow with business authorization.

## 12 - Idempotency and retries

### 45. What makes checkout idempotent?
The key is unique per customer and stored with a canonical hash of sorted cart items and maximum total. Repeating the same key and body returns the existing order. Reusing it for a different body returns 409. Idempotency is a persisted business contract, not an in-memory request cache. A new key means a new intended purchase, so client-generated keys do not prevent deliberate duplicate purchases.

### 46. Why include maximumTotal in the hash?
It is part of the customer's authorization for the purchase. Changing the price ceiling changes the request's meaning even if item quantities are identical. Decimal formatting and sorted item order make the hash stable across equivalent representations. Hashing arbitrary JSON bytes would make property order and formatting accidentally change idempotency semantics.

### 47. Why backoff and jitter?
Backoff reduces repeated pressure during outages. Jitter spreads retries so many pending orders do not all retry at the same instant. RetrySchedule takes an explicit random value and timestamp, producing a bounded equal-jitter delay with a sixty-second cap. Property tests check the delay bounds. Business rejection such as insufficient stock should not be retried as if it were a network outage.

### 48. Is this exactly-once processing or event sourcing?
Neither. Delivery and execution attempts can repeat; durable idempotent effects provide the needed outcome. OrderEvent rows are audit records, while the current Order row is authoritative state, so the system is not rebuilt from an event stream. A broker/outbox could improve dispatch at scale, but consumers still need deduplication and ordering decisions. Use precise terms in an interview.

## 13 - Testing fundamentals

### 49. What distinguishes unit, component and integration tests?
A unit test isolates a small business behavior, a component test exercises orchestration with controlled ports, and an integration test crosses a real adapter boundary such as SQL or the HTTP host. These labels can overlap and should communicate purpose. A fake IOrderStore makes failure scenarios cheap; SQL tests verify isolation, constraints and rowversion that the fake cannot reproduce.

### 50. Why not use EF InMemory for everything?
It does not reproduce SQL Server's relational constraints, transaction isolation, rowversion, query translation or deadlocks. Passing tests there could hide the project's most important correctness failures. This suite creates disposable real SQL databases from actual scripts and deletes only generated names. Fast domain/component tests still run without SQL, preserving a useful feedback loop.

### 51. What is a property-based test?
It asserts a general relationship across generated inputs instead of a few named examples. Reserving and restoring a valid quantity should conserve stock; valid priced orders should calculate exact totals; retry delay must stay bounded. FsCheck runs 300 cases per property and reports a failing input for reproduction. It complements example tests for named edge cases and does not prove all possible inputs.

### 52. How do you keep tests meaningful?
Assert observable outcomes and boundaries rather than copying the implementation expression. Use deterministic time for lockout, fresh contexts for persisted state and explicit failure injection for recovery. Keep one reason for a test to fail where practical. A regression test should fail on the old defect. Do not weaken business assertions just because a race or mutation exposes an issue.

## 14 - Advanced verification

### 53. What do contract tests check here?
They verify the InventoryClient's HTTP method, stable order-ID path, item payload, price response and status handling. A real Inventory-host recovery test also checks provider compatibility. A stubbed consumer test alone cannot prove the deployed provider agrees. For separately released teams, a published contract and compatibility gate would be a reasonable next step.

### 54. What does a 66.67% mutation score mean?
It is the initial scoped Account.cs result: 20 killed mutants out of 30 considered, with 8 survivors and 2 no-coverage; four were ignored by Stryker. The surviving mutations were strings/defaults, including overwritten initial values and message text. Inspect each survivor rather than treating the number as a universal quality score. This does not describe all projects or establish production readiness.

### 55. How do coverage and mutation testing differ?
Coverage tells whether execution reached code; mutation asks whether changing code causes an assertion failure. A test may execute every line without checking the result. Mutants can also be equivalent to the original behavior, so interpretation matters. The project emits per-suite Cobertura reports and an HTML mutation report, and records limited scope instead of claiming 100% correctness.

### 56. How do you test security without promising no vulnerabilities?
Test specific threats: invalid JWT attributes, role escalation, another customer's ID, refresh replay, missing internal credentials, proxy spoofing, weak config and error leakage. Scan known dependency advisories and review trust boundaries. Add external penetration testing, deployment review and abuse monitoring for real use. Absence of failures in these checks is evidence for those cases, not a proof of universal safety.

## 15 - Performance and observability

### 57. Microbenchmark or load test: which would you choose?
Use BenchmarkDotNet to investigate a small CPU/allocation hotspot under controlled conditions. Use a load test to measure an API with network, authentication, SQL and concurrency. The project's bounded loopback probe reports p50/p95 and status counts; it is not a capacity assessment. Tiny domain-operation nanoseconds do not predict orders per second. Establish a realistic workload before optimizing.

### 58. What does p95 latency mean?
Approximately 95% of recorded requests completed at or below that duration in the sample. It is not the maximum, and a small sample can be unstable. Record the endpoint, request count, concurrency, cache state, hardware and error rate with the number. A fast average can conceal slow tail requests or rejected traffic; 429 responses must not be counted as successful business throughput.

### 59. Why Serilog structured logging?
Named fields such as Service, TraceId, order ID and elapsed time make events searchable without parsing free-text sentences. Avoid logging passwords, bearer tokens, refresh tokens, full request bodies and sensitive SQL parameters. Logging every exception detail can leak data. The current logs deliberately limit unexpected-error details; production needs centralized storage, retention and alerting policies.

### 60. What would you monitor first?
Old pending orders, repeated coordinator failures, authentication abuse, SQL connection failures, 5xx/429 rates and latency. Liveness proves the host responds; readiness here checks its database connection, not every dependency or schema version. A healthy endpoint is not proof that orders are progressing. Add metrics/traces and operational alerts according to a measured service objective.

## 16 - Docker and deployment

### 61. What are an image, container and volume?
An image is the packaged filesystem/configuration used to start a container. A container is a running isolated process environment. A volume stores data beyond a container's lifetime. Compose starts SQL, an initialization job and three APIs on a shared network. Removing a container is different from deleting its SQL volume; docker compose down -v intentionally removes persisted data.

### 62. Why a multi-stage Dockerfile and non-root user?
The build stage has the SDK and compiles the service; the runtime stage contains the published output and ASP.NET runtime. Running API processes as non-root, dropping capabilities and using a read-only root filesystem reduce privileges and accidental writes. They do not replace application authorization, patched images, secrets management or host security. The local Compose file is Development mode, not a production TLS template.

### 63. Why is localhost wrong for another container?
Inside Sales, localhost refers to Sales' own container. Compose provides the Inventory service name on its internal network, so the configured URL is http://inventory:8080. Host port 5102 is for a client on the developer machine. SQL similarly uses service name sql inside Compose and localhost,14333 from host tools. Distinguish container ports from published host ports.

### 64. What blocked Docker verification on the delivery machine?
Docker Desktop's backend reported HCS_E_HYPERV_NOT_INSTALLED and no virtualization available, causing API 500 errors. WSL2 requires the relevant Windows feature and hardware/firmware virtualization support. The project was exercised natively against SQL Server instead; Compose configuration was checked but container execution was not claimed. Fix host prerequisites before debugging application images, and do not factory-reset data as a first step.

## 17 - Database work in a company

### 65. What do you ask before connecting to a company SQL server?
Ask for the environment, host/instance/port, database ownership, approved VPN/network path, authentication, TLS requirements and least-privilege access procedure. Obtain development access first and read the team's migration process. SSMS uses your identity; the deployed API may use a separate service identity. Never assume the developer needs sa or a copy of production customer data.

### 66. Where should connection strings live?
Nonsecret defaults may be in configuration, but credentials should come from approved development storage or production secret/identity systems. ConnectionStrings__Database is the environment-variable representation of the nested ASP.NET configuration key. User Secrets keeps development values out of the repository but is not a production vault. A private GitHub repository does not make committed passwords safe.

### 67. How would you deploy a schema change?
Add a new numbered migration, never edit one already applied. Test on a fresh database and a staging copy at the previous schema version. Review locks, table size and backward compatibility, then deploy through a separate migration identity after backup/restore planning. Use expand-and-contract for destructive changes. This project's checksum ledger detects edits; it is not a substitute for a release process.

### 68. What do you do after a database timeout?
Separate network/DNS, login, TLS and database selection failures from a slow query. Use trace IDs and bounded diagnostic queries, then inspect blocking, deadlocks and execution plans with the DBA. Do not simply increase every timeout or add random indexes. Reproduce safely and measure. If the timeout followed a write, account for an unknown commit outcome using idempotency.

## 18 - Cloud databases and operations

### 69. Managed database or SQL Server on a VM?
A managed database reduces engine administration and supplies platform backup/availability features; a VM offers more control and more operational responsibility. Both need schema design, access policy, monitoring and restore verification. Costs and compatibility depend on workload and requirements. The current instance-level migration/bootstrap tool needs adaptation for pre-provisioned managed databases such as Azure SQL Database.

### 70. How should an online API reach its database?
Prefer private network paths and restrict database access to approved application/admin identities. Public HTTPS for the API does not require a publicly exposed SQL port. Use trusted TLS and least privilege. Managed identity can remove a stored SQL password where supported, but the platform identity still needs database permissions. Do not solve a TLS failure by copying development TrustServerCertificate=True into production.

### 71. What are RPO and RTO?
RPO is the acceptable amount of data loss measured in time; RTO is the acceptable time to restore service. The business sets these objectives, and backup/replication/recovery design must satisfy them. A successful backup notification does not prove a restore works. Practice restoring to an isolated environment and verify application consistency across the three service databases.

### 72. Can you fix a stuck order directly in SQL?
Not casually. Changing Sales.Status alone can disagree with Inventory stock/reservation state and hide the original failure. Investigate the trace, service credential, dependency health and retry history first. A reconciliation tool should compare both services, make authorized compensating changes and record an audit trail. Operational convenience is not a reason to bypass business invariants without a controlled incident process.

## 19 - Change scenarios

### 73. How would you add multiple branches?
Define whether products/prices are shared and stock is branch-specific. Introduce branch ownership in stock/reservation keys, authorization scopes and uniqueness rules, and ensure every query is correctly scoped. Add cross-branch isolation tests before exposing the feature. It is more than adding BranchId to a DTO: idempotency, staff permissions, migrations and inventory transfers all need a business design.

### 74. How would you add expiry lots or weighted goods?
Expiry lots need lot-level stock, receipt/expiry information and a defined allocation policy such as earliest eligible expiry. Weighted goods require decimal quantities, units, conversion and rounding rules. Both change reservation and pricing invariants, API contracts, SQL precision and tests. Do not quietly reinterpret the current integer Quantity as kilograms; introduce an explicit model and migration path.

### 75. How would you add payments?
Model payment intent, authorization/capture/refund states and provider idempotency keys. Verify signed callbacks, handle duplicate/out-of-order events and reconcile provider outcomes. Coordinate stock expiry and payment failure through durable workflow states. Never store raw card details in this database. Payment capture and physical handover are different events, so the existing Fulfilled flag should not be overloaded.

### 76. How would you scale the worker?
First measure queue age and bottlenecks. Add leases/partitioning so multiple workers avoid repeatedly selecting the same rows, while retaining idempotency for lease expiry and crashes. A transactional outbox and broker may improve dispatch, but introduce operational costs. Shared rate limiting and centralized observability also become necessary. The current single-worker deployment does not claim unlimited horizontal scalability.

## 20 - Practical interview exercises

### 77. Demonstrate the project live in five minutes.
Show the architecture map, run smoke checks, log in through Postman, create/receive a product, submit an order and poll confirmation. Repeat the same checkout key to show one order, then attempt access as another customer and show 404. Finish with a focused concurrency or recovery test and explain what it proves. Prepare a clean synthetic environment and never display the credentials file during screen sharing.

### 78. How would you investigate a failed test?
Read the first meaningful exception and assertion, identify whether it is setup, a product regression or a test assumption, and reproduce the smallest case. A SQL deadlock can be wrapped by EF, so recognize the actual underlying 1205 without swallowing unrelated errors. Fix the behavior or narrowly correct the test harness, then rerun relevant suites. Do not mark failures skipped just to obtain green output.

### 79. What should you say about production readiness?
The project implements and verifies important backend patterns, with documented limitations. Production readiness also requires deployment-specific security review, patched infrastructure, monitoring, backup/restore rehearsal, load objectives, key management and operational ownership. Docker runtime validation was blocked on this host. Explain evidence and remaining work clearly; do not equate passing tests with a security guarantee.

### 80. How should this appear on your CV?
Use a truthful title such as "HypermarketHub - .NET 10 Backend Portfolio Project" unless a real client commissioned it. Describe three services, SQL transactions/idempotency, role authorization and verified test categories. Avoid invented clients, revenue, users or performance figures. A private repository can be shared with an interviewer through explicit access; prepare a sanitized diagram and demonstration without secrets.

## Source map and practice plan

Architecture: docs/Architecture.md and README.md. Domain rules: Account.cs, Product.cs and Order.cs. Orchestration: InventoryService.cs, OrderService.cs and RecoveryWorker.cs. Security: WebDefaults.cs, JwtValidationKey.cs, TokenIssuer.cs and AuthService.cs. Database and deployment: sql/, tools/Database, compose.yaml and docs/Database-Operations.md. Verification: tests/, docs/Testing.md and docs/Verification.md.

Week 1: run the app, draw the request path, explain questions 1-24. Week 2: trace login/refresh and execute security/SQL tests, questions 25-40. Week 3: reproduce recovery and study contracts/mutation/coverage, questions 41-60. Week 4: rehearse deployment/database incidents and implement one small tested feature, questions 61-80. For every answer, name one source file, one failure case and one tradeoff.
