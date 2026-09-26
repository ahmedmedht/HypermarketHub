# HypermarketHub Backend Engineering Study Guide

## 01 Understand the business before the code

Read the code: `README.md and src/Sales.Domain/Order.cs`

HypermarketHub manages a single hypermarket's packaged goods. An employee creates a product with a unique barcode, sets its EGP price, and receives stock. A customer selects product IDs and quantities. The backend decides whether stock exists and calculates the actual price. A staff member can then fulfill the order, or an authorized person can request cancellation before fulfillment begins.

Start with three questions for every operation: who may request it, which service owns the decision, and what must remain true if the process stops halfway? For a purchase, the customer must be authenticated, Inventory owns stock and price, and retries must never deduct stock twice. These questions determine more of the architecture than the choice of a particular library.

The supported unit is a whole packaged item. Quantity 2 means two cartons, not two kilograms of a variable-weight product. Category is a label. The application does not calculate taxes, process card payments, maintain supplier invoices, track expiry lots, handle refunds or reconcile cash registers. Fulfilled means the staff workflow has committed the order to handover. Do not present this system as a complete retail ERP.

The three roles describe actual responsibilities. Customer sees their own orders. Staff operates products, stock and order fulfillment. Owner can also administer accounts. Staff and Owner may place their own orders, which is useful for assisted sales, but they do not submit another customer's ID during checkout.

Example: a carton of milk costs EGP 55 and has 10 available units. A customer requests two units and accepts a maximum total of EGP 120. Inventory reserves two units, returns a price snapshot, and Sales records EGP 110. If the price becomes EGP 65 before reservation, the EGP 130 result exceeds the customer's ceiling; the coordinator restores stock and rejects the order.

Study exercise: write the allowed sequence for receiving five units, buying two, cancelling that order and buying one for fulfillment. The available stock should end at four. Explain why cancellation after fulfillment needs a separate returns feature.

## 02 Navigate the solution and the runtime

Read the code: `global.json and Directory.Build.props`

A .NET solution groups projects but does not run all of them automatically. HypermarketHub has three executable web hosts. Each host has its own process, configuration, dependency-injection container and database connection. Building the solution compiles all projects; Start-Local launches the three API DLLs independently.

global.json selects SDK 10.0.401. TargetFramework net10.0 selects the application framework. These are related but different: an SDK contains build tools, while a runtime executes a compiled application. Directory.Build.props applies nullable references, implicit using directives, warnings as errors and package lock-file generation across the solution. A compatible SDK is essential even if an older runtime is already installed.

The Domain project is small and framework independent. Application references Domain. Infrastructure references Application and adds EF Core, cryptography or HTTP adapters. API references the adapters to construct the application. BuildingBlocks.Core contains small shared guards and roles, while BuildingBlocks.Web contains technical web defaults. Sharing business entities between services would create stronger coupling, so Sales does not reference Inventory's Domain project.

The .csproj files declare project references and NuGet package versions. packages.lock.json records resolved direct and transitive dependencies. Restore with --locked-mode in CI so an unexpected dependency graph change fails instead of silently changing a build. Dependency updates should be reviewed and accompanied by regenerated lock files and relevant tests.

Read the system in this order: Sales.Api/Program.cs, Sales.Application/OrderService.cs, Sales.Domain/Order.cs, Sales.Infrastructure/OrderStore.cs, then Sales.Api/RecoveryWorker.cs. This follows a real request through the system rather than reading files alphabetically.

Useful commands:

```powershell
dotnet --version
dotnet restore --locked-mode
dotnet build
dotnet test tests/HypermarketHub.Tests -c Release
```

Exercise: locate the executable hosts and explain why running only Identity does not start Inventory. Then identify which projects would need to change if Inventory moved to a different SQL Server instance. Configuration changes should be sufficient for that move.

## 03 Clean Architecture and dependency inversion

Read the code: `src/Sales.Application/OrderService.cs`

Clean Architecture protects business decisions from delivery and storage details. Order.Cancel expresses a state rule without knowing anything about an HTTP request or SQL table. OrderService coordinates a use case through IOrderStore. OrderStore implements that interface using EF Core. This allows the use-case tests to provide a simple in-memory test double without changing the business code.

Dependency inversion means a high-level use case defines the contract it needs; an outer adapter implements it. It does not mean introducing an interface for every class. IOrderStore is useful because it separates persistence. An interface around a simple immutable request record would add little value. This project also avoids a generic repository that exposes arbitrary queries and weakens the service boundary.

The API is the composition root. It calls AddScoped to associate IOrderStore with OrderStore, and binds HTTP input to CheckoutInput. Application does not call HttpContext or DbContext. Domain validates quantities and transitions. Infrastructure handles query composition, database uniqueness and concurrency exceptions. An external service call is behind IInventoryClient.

Identity uses a pragmatic variation: AuthService is an infrastructure adapter that coordinates password hashing, persisted account state and refresh-session transactions. Credentials validation and IAuthService remain in Application. A larger identity subsystem could split this orchestration into more application ports. The documentation states this compromise because folder names alone do not prove perfect separation.

Clean code here means meaningful types, explicit invariants, bounded inputs, narrow operations, understandable error behavior and tests of business outcomes. It does not require a mediator library or a very large class hierarchy. When adding a feature, first ask where its decision belongs and which layer should own its dependencies.

```text
HTTP endpoint -> OrderService -> Order domain rules
                       |
                   IOrderStore
                       ^
                   OrderStore -> SQL Server
```

Exercise: add a maximum cart-line count test. The rule belongs with cart validation, not inside a SQL query. Next consider sending a confirmation email: introduce a delivery boundary and durable dispatch rather than making Order call an SMTP server.

## 04 Why three microservices and three databases

Read the code: `docs/Architecture.md`

A microservice is independently hosted and owns a business capability. Identity owns credentials and sessions. Inventory owns products, stock movements and reservations. Sales owns orders and their progression. These boundaries allow a service to change its database schema without requiring another service to join its tables.

The local environment puts three databases on one SQL Server instance. That is a development cost choice, not permission for cross-database joins. Orders.CustomerId is a logical account reference, and OrderLine.ProductId is a logical product reference. SQL cannot enforce cross-service ownership with the local foreign keys used here. The application obtains trusted product information through Inventory instead.

Sales stores product names and unit prices as snapshots. Suppose milk is renamed next month and its price changes. An existing fulfilled order must still show the name and price at reservation time. Reading the current product price for historical orders would make totals unstable. A snapshot is intentional duplication with a clear historical meaning, not a replacement for Inventory's source of truth.

Microservices introduce costs. Network calls fail independently, deployment involves several processes, configuration grows, and one SQL transaction cannot safely span the entire workflow. A modular monolith is often a sensible starting point for a small business. This project uses microservices because the requested learning goal includes independent services and distributed failure handling.

The integration uses HTTP because the workflow has one direct Inventory dependency and modest scale. There is no broker to install. At higher volume, a transactional outbox and message transport could carry work, but idempotent consumers would still be required. Adding a queue does not remove duplicate delivery or compensation problems.

Exercise: explain why Sales does not directly decrement Products.Stock. Then describe what would happen if Inventory were unavailable for one minute. The accepted order stays durable and pending, and the worker tries again later; a successful checkout response is not yet a successful stock decision.

## 05 Domain models and invariants

Read the code: `src/Inventory.Domain/Product.cs and src/Sales.Domain/Order.cs`

An invariant is a condition that must remain true after an allowed domain operation. Product stock must not be negative. A price must be positive, at most EGP 1,000,000 and have no more than two decimal places. A reserved quantity must be an integer from 1 to 1000. A cart has between one and fifty distinct products. These rules are enforced before persistence.

Product uses private setters for important state. Callers edit through Create, Edit, Adjust and Reserve rather than assigning arbitrary stock. Reserve first validates product availability and quantity, then adjusts stock. If validation fails, the entity does not lose stock. SQL check constraints provide a second barrier against invalid stored values.

Order has named transitions. Pending can become Confirmed after an inventory result. A cancellation passes through CancellationPending so the system does not claim that stock has been restored before the remote operation succeeds. A staff fulfillment passes through FulfillmentPending before Inventory finalizes the reservation. Order.Cancel refuses states already committed to fulfillment.

decimal is used for money. Binary floating-point types can introduce rounding surprises in financial arithmetic. SQL stores prices as decimal(18,2). Quantity multiplied by unit price produces a deterministic order total under the defined limits. This release has no tax-rounding policy because taxes are not modeled.

RuleException carries an HTTP-oriented status as a pragmatic shared error code. A purer domain model could instead expose named domain errors and let the API map them. Here the small shared class avoids repeating error translation while keeping web-framework references out of Domain.

Exercise: inspect the tests for invalid price, negative stock and forbidden fulfillment. Change an invariant in a branch and confirm the relevant test fails. Do not write a test that merely repeats the implementation's exact expression; check observable behavior, such as preserving stock when a reservation is rejected.

## 06 HTTP endpoints and dependency injection

Read the code: `src/Inventory.Api/Program.cs and src/BuildingBlocks.Web/WebDefaults.cs`

ASP.NET Core Minimal APIs bind route values, JSON records and registered services to endpoint parameters. An endpoint should translate a request into a use case and translate its result into HTTP. The Inventory create endpoint accepts ProductInput, calls InventoryService and returns 201 with a resource URL. It does not contain a SQL command or password check.

Scoped services are created once per request scope. DbContext is scoped because it tracks changes for one unit of work and is not thread safe. The background worker creates its own scope for each order; it cannot safely reuse a request's DbContext or keep one indefinitely. TokenIssuer is a singleton holding the signing key, while HttpClient is supplied through the HTTP client factory.

The middleware order matters. Exception handling surrounds the request. Security headers and a trace scope are attached. Rate limiting runs before the endpoint. Authentication creates the principal from a valid token. Authorization decides whether the principal satisfies a role policy. Only then does the protected handler execute.

HTTP 401 means authentication failed or was absent. HTTP 403 means the authenticated caller lacks a required permission. This API uses 404 for another customer's order so it does not reveal that the object exists. HTTP 409 means a conflict with current state, such as stale product version or reused idempotency key. HTTP 202 explicitly means accepted asynchronous work.

The global body limit is 64 KiB. Lists have bounded page sizes and searches have bounded lengths. These controls keep accidental or hostile requests from asking the server to materialize unlimited work. They do not replace capacity planning and load testing.

Exercise: follow a Customer attempting POST /api/v1/products. Authorization should stop the call before Create is executed. Then follow a Staff request containing an invalid price: authorization passes, but the domain rejects the input. The two failures should produce different status codes for different reasons.

## 07 Authentication and password protection

Read the code: `src/Identity.Infrastructure/AuthService.cs`

Authentication establishes who a caller is. The login endpoint normalizes the email, loads an account, verifies its password and issues tokens. A password is never stored in plaintext or reversibly encrypted. ASP.NET Core PasswordHasher stores a versioned, salted PBKDF2 hash. The configured iteration count is 210,000 and successful verification can upgrade an older hash when the framework requests rehashing.

The password rule requires twelve to 128 characters, uppercase, lowercase, a digit and a symbol. This is a local policy, not a claim that complexity alone makes passwords safe. Rate limits and account lockout also matter. Five failed attempts cause a fifteen-minute lockout, and the failure counter and lock state live in SQL so restarting the process does not erase them.

Login changes occur inside a serializable transaction. This reduces races between simultaneous attempts updating the same account. Unknown emails receive a generic failure and perform a hashing operation to reduce obvious timing differences. Exact timing equality is not promised; database access and locked-account paths can still differ. The design avoids returning 'email exists' on login.

Account administration is separate from registration. The public register route hardcodes Customer regardless of an extra JSON role value. Owner creates Staff through a protected route. An Owner account is created through an offline bootstrap command using generated credentials, and an existing Owner is protected from disable through the API.

This is not a complete identity product. Email verification, password reset, MFA and password-change endpoints are not present. For public production use, a reviewed OIDC provider is a strong next step. The project is useful for understanding the underlying mechanics and trust boundaries.

Exercise: run the SQL test that submits five wrong passwords and then the correct one. Explain why the correct password still fails during the lock window, and why returning the stored password hash in an account response would be unacceptable.

## 08 JWT access tokens and authorization

Read the code: `src/BuildingBlocks.Web/WebDefaults.cs and src/Identity.Infrastructure/TokenIssuer.cs`

A JWT is a signed set of claims. This application issues sub for the account ID, role for authorization and jti for token identity. The token has an issuer, audience, start time and expiry. JWT payloads are readable; they are not a place for passwords or sensitive personal information. The payload contains no email address here.

Identity signs with its RSA private key. Inventory and Sales only need the public key to validate signatures, so they cannot mint new valid access tokens with their normal configuration. The validator requires RS256 and checks signature, issuer, audience and expiry. This avoids accepting a token merely because it looks like JSON with a role field.

The token is valid for ten minutes with fifteen seconds of clock tolerance. A principal's role is a snapshot at issuance. Disabling the account prevents future login and refresh, but an existing access token can remain usable until its short expiry. Immediate revocation would require introspection, a denylist or a different identity architecture. Logout is therefore not a promise to invalidate every issued JWT immediately.

Role checks and ownership checks solve different problems. Staff may access all orders. Customer may access only the order whose CustomerId equals their validated sub. A UUID makes an ID hard to guess but is not an authorization check. The order service returns 404 if a customer targets another account's order.

The requested basic authentication capability is implemented with login and bearer tokens. HTTP Basic, which repeatedly sends a username and password, is not enabled. Every API request outside local Development/Testing must use HTTPS. Token signing protects authenticity; TLS protects transport confidentiality.

Exercise: decode a test token locally without modifying it and identify its claims. Then alter role to Owner and send it. Signature validation should reject the tampered token with 401. Never use a real token on a third-party decoder site.

## 09 Refresh token rotation and replay detection

Read the code: `src/Identity.Domain/Account.cs and src/Identity.Infrastructure/AuthService.cs`

Access tokens are short lived, while a refresh token lets a client obtain a new pair without repeatedly sending its password. HypermarketHub generates 48 random bytes and returns them as a base64 secret. SQL stores only a SHA-256 token hash. The secret has high entropy, so a fast hash is appropriate for lookup; this differs from a human-chosen password, which needs expensive password hashing.

Each refresh session belongs to an account and a family. On refresh, the old session is marked revoked and a new session is inserted with the same family ID, inside one serializable transaction. The client must replace both saved token values. Reusing the previous refresh token is treated as a possible theft signal and revokes the entire family, including a successor token.

Rotation means a lost refresh response is awkward. If the server committed the rotation but the client never received the new secret, blindly retrying the old secret triggers replay protection. Reauthentication is the safe recovery in this implementation. A production identity provider may offer more elaborate reuse-detection policies, but that tradeoff must be deliberate.

Refresh sessions expire seven days after issuance. Rotation issues another seven-day session, so this implementation has no absolute family lifetime. Revoked records remain useful for replay detection. Deleting them immediately would prevent the server from connecting a reused token to its family. A retention policy must preserve the security window before cleaning old records.

Logout finds the presented refresh secret by its hash and revokes the family. It is idempotent for missing sessions and returns no token details. Account disable revokes all that account's refresh sessions. Neither action changes the already-issued access-token expiration behavior explained in the previous chapter.

Exercise: login, refresh once, then attempt to refresh using the first secret. Next try the second secret. Both refresh attempts should fail after replay detection. This behavior is covered by a real SQL integration test rather than only a mocked token store.

## 10 EF Core and SQL Server persistence

Read the code: `src/Inventory.Infrastructure/InventoryDb.cs and sql/`

EF Core maps C# entities to SQL tables and tracks changes within a DbContext. The configuration defines primary keys, foreign keys, maximum lengths, decimal precision, indexes and rowversion columns. Business validation runs before writing, while SQL constraints remain the final barrier when data reaches the database.

Read-only listings use AsNoTracking to avoid unnecessary change tracking. Queries are filtered and paginated before materialization, so the database performs the work. The list API caps page sizes. Sales includes order lines and events when loading an aggregate for transitions. AsSplitQuery avoids a large cartesian result when two child collections are included.

Unique indexes protect decisions that cannot rely on an earlier 'does it exist?' query. Two requests might both observe that a barcode is absent. Only the unique index can decide which insert succeeds. The adapter translates a duplicate key into a 409 response. The same principle is used for normalized emails, refresh hashes and checkout idempotency.

Stock changes and their movement record are saved together. If one fails, the unit of work rolls back. The application does not log sensitive EF parameter values. LINQ input values are sent as SQL parameters rather than concatenated into a command string. The separate migration tool strictly validates database prefixes before using them as identifiers.

A useful EF detail appears in OrderEvent. Domain code assigns its GUID before adding it to a loaded order's collection. The mapping uses ValueGeneratedNever so EF treats that new child as an insert rather than assuming a generated non-default key identifies an existing row. The recovery integration test exposed this mistake during development and now guards the workflow.

Exercise: open Inventory.001.sql and find the barcode index, price precision and stock check constraint. Then compare them with InventoryDb. Explain why SQLite or EF InMemory would not validate SQL Server rowversion and locking behavior accurately.

## 11 Concurrency and preventing overselling

Read the code: `src/Inventory.Application/InventoryService.cs`

Concurrency means operations overlap. Imagine two customers each buying the last milk carton. A naive implementation reads stock 1 twice, then both requests subtract one. An in-memory lock in one API process would not protect another process or a direct database writer. The database must participate in the invariant.

Reserve opens a serializable transaction, checks the reservation ID and loads products in deterministic ID order. It validates every item, adjusts stock, records movements and stores the reservation snapshot before committing. If any item is unavailable, disposing the transaction rolls back earlier changes. A multi-item cart therefore cannot silently become a partial order.

Serializable isolation can block concurrent transactions and can produce deadlocks. The system does not claim every request always succeeds on its first attempt. The worker retries failed operations later using the same reservation ID. The concurrency test asserts that exactly one successful reservation can consume the last unit, not that all competitors receive the same error type.

Employee editing uses optimistic concurrency as well. A product response contains a base64 rowversion. The employee sends that version with an edit or stock correction. The adapter compares it and EF also checks it in the update. A conflict tells the caller to reload, inspect current data and decide again rather than overwriting a colleague's changes.

The stock capacity is ten million units per product. A positive receipt counts cancellable reservations too, leaving room for their possible return. Finalized sales stop consuming that cancellation allowance. This avoids accepting a receipt that makes a later cancellation impossible due to capacity overflow.

Exercise: create one unit of stock and launch competing reservations. Verify the persisted stock is zero and only one reservation succeeded. Next load the product in two clients, change it in the first and submit the old version in the second. Expect a conflict rather than a silent lost update.

## 12 Idempotency and request identity

Read the code: `src/Sales.Application/OrderService.cs and src/Sales.Infrastructure/OrderStore.cs`

An idempotent operation can be retried without repeating its business effect. HTTP clients retry after timeouts, users double-click and mobile connections drop. None of those events prove that the first request failed on the server. A purchase endpoint therefore needs a stable identity for the customer's intended operation.

Checkout requires a non-empty UUID in Idempotency-Key. Sales combines it with the authenticated CustomerId in a unique database index. The application sorts items and hashes a canonical representation of product IDs, quantities and the maximum total. The same key and same body return the existing order. The same key with a changed body produces a 409 conflict.

The uniqueness constraint closes a race that an application-level lookup cannot close alone. If simultaneous requests both attempt insertion, one wins. The loser clears failed tracked entities and loads the existing order, then verifies its request hash. Different customers have separate key namespaces; one customer cannot reuse a key to access another customer's order.

Inventory independently implements idempotency using the order ID as its reservation ID. It also checks a canonical item hash. If a reservation already exists, it returns the stored original prices without subtracting stock again. This protects the boundary between two databases, not merely the browser-to-Sales boundary.

Idempotency does not prevent deliberate multiple purchases with different keys. Fraud limits, unpaid reservation expiry and payment controls are separate business concerns. A system should not advertise idempotency as a complete anti-abuse mechanism.

```http
Idempotency-Key: 30c677de-9ccb-45b1-82c6-8e62a3f4b7d5
```

Exercise: send the same checkout twice with the same key. Record that both response IDs match. Change quantity but keep the key and expect 409. Finally change the key and explain why a second order is now valid behavior.

## 13 The persisted saga and crash recovery

Read the code: `src/Sales.Application/OrderService.cs and src/Sales.Api/RecoveryWorker.cs`

A saga is a sequence of local transactions coordinated into a business workflow. There is no transaction spanning the Sales and Inventory databases. Sales first commits a Pending order and returns 202. The background coordinator later asks Inventory to reserve stock, then records Confirmed or Rejected in Sales.

The dangerous moment is between two commits. Inventory may commit stock and the Sales process may stop before saving Confirmed. If recovery created a fresh reservation identity, the customer could lose stock twice. Instead the restarted worker uses the same order ID. Inventory returns the existing snapshot, and Sales completes its own transaction safely.

The Orders table is the durable work source. Pending states are indexed with NextAttemptAt. The worker polls every two seconds, takes up to fifty due IDs and creates a fresh dependency-injection scope for each one. On failure it records another attempt and delays subsequent work with equal-jitter exponential backoff capped at sixty seconds. Restarting a process does not erase these records.

This provides at-least-once attempts and idempotent effects, not exactly-once network delivery. Two workers can select the same order; Inventory idempotency protects stock, and Sales rowversion prevents one stale transition overwriting another. One Sales replica is recommended initially because there is no work lease or partition strategy to avoid duplicate effort at scale.

OrderEvents are persisted audit entries. They are not messages published to a broker and not a full event-sourced model. Adding email or payment integration later should use a transactional outbox or another durable dispatch mechanism so a committed order cannot lose its notification during a crash.

Exercise: inspect Crash_after_reservation_is_recovered_without_second_deduction. It deliberately commits Inventory and leaves Sales Pending, then runs the coordinator. Explain why this test is more meaningful than asserting only that an HTTP method was called once.

## 14 Cancellation compensation and fulfillment

Read the code: `src/Inventory.Application/InventoryService.cs and src/Sales.Domain/Order.cs`

Cancellation is a request to undo the stock effect, not a simple status assignment. Sales persists CancellationPending and the worker calls Inventory release. Inventory restores every line and records positive stock movements in one transaction. Only after that succeeds does Sales become Cancelled. Repeated release calls detect Released and do not add the stock again.

Messages can arrive out of order even without a broker. A cancellation might reach Inventory before a delayed reserve call. Release therefore creates a released reservation even when none exists. This empty record is a tombstone: a late reserve sees it and refuses to deduct stock. Deleting the tombstone too early would reopen the race.

An over-budget reservation uses the same compensation mechanism. Sales records a failure reason and CancellationPending, releases Inventory, and then becomes Rejected. This is different from an out-of-stock rejection: in the latter case Inventory's transaction never committed any deduction, so compensation is unnecessary.

Fulfillment has its own durable boundary. A Staff request moves Confirmed to FulfillmentPending. From that point cancellation is forbidden. The worker finalizes Inventory's reservation, then records Fulfilled. Finalization is idempotent and prevents any later release from putting already-sold goods back into available stock. It also removes those units from the capacity reserved for potential cancellation.

Concurrent cancel and fulfill requests are serialized by Sales rowversion checks. One transition can win; a stale competing save conflicts. The losing operation must not perform its remote effect before its own intent is durable. That is why the endpoint persists intent and the worker does the remote work afterward.

Exercise: distinguish Pending, Confirmed, FulfillmentPending and Fulfilled in your own words. Then explain why a return after handover should create a reviewed return transaction with its own stock movement and financial implications, rather than reuse Cancel.

## 15 Logging health and operational diagnosis

Read the code: `src/BuildingBlocks.Web/WebDefaults.cs and docs/Runbook.md`

Serilog writes structured JSON events. A message template such as 'Order {OrderId} will be retried' preserves OrderId as a searchable field rather than hiding it inside an interpolated string. Each host adds its service name. HTTP requests include status and elapsed time, and a trace ID is attached to the response and logging scope.

The trace ID connects a client's error report with server activity. .NET HTTP instrumentation can propagate the W3C trace context across calls. This project does not deploy an OpenTelemetry collector, metrics backend or distributed-trace dashboard. Trace identifiers and JSON logs are a useful foundation, but they are not a complete observability platform.

Sensitive payloads are deliberately not logged. Passwords, authorization headers and refresh secrets must stay out of logs and public reports. Unexpected errors return a generic message. The worker records an exception type and order identifier so an operator can inspect configuration and state without automatically publishing exception text containing data.

Liveness says the web process responds. Readiness checks its database connection. Sales readiness does not guarantee Inventory availability or that every order has finished. Durable asynchronous systems need business-level monitoring: old pending records, repeated attempts, failed login patterns and unusual stock adjustments.

In a local run inspect .local/Sales.log and query pending Orders ordered by CreatedAt. First confirm Inventory readiness and key/URL configuration. Do not 'fix' an incident by changing an order status directly in SQL; the stock effect may disagree. Recovery should resume the coordinator or apply a reviewed business repair.

Exercise: temporarily stop Inventory in a disposable environment, submit an order and observe Pending. Restart Inventory and watch it become Confirmed. Explain why logs should contain the order ID but not the customer's bearer token. Do this after the normal happy-path demonstration so you understand the expected flow first.

## 16 Testing behavior at several boundaries

Read the code: `tests/HypermarketHub.Tests and tests/HypermarketHub.SqlTests`

Unit tests execute domain rules without web hosts or SQL. They validate money, quantity, stock and state transitions quickly. Use-case tests inject small adapters to simulate inventory failure, unavailability and ownership. The architecture test checks that Domain assemblies do not reference EF Core, ASP.NET Core or Infrastructure assemblies.

Integration tests use an actual SQL Server. The fixture generates unique HH_Test databases, applies the committed migration scripts and creates temporary signing keys. It does not use EF InMemory as a substitute. Tests exercise unique constraints, serializable transactions, rowversion and persisted refresh-token behavior that a fake database would not reproduce.

WebApplicationFactory hosts the actual API pipeline in memory while using those real databases. Tests verify 401/403 responses, customer-only registration, token tampering and cross-customer 404 behavior. This catches missing authorization metadata that a service-level unit test could miss.

The fixture deletes only its generated database names after checking their exact naming pattern. TEST_SQL_CONNECTION must be configured; otherwise the suite fails clearly. It does not silently skip essential database tests. CI supplies a temporary SQL Server container and uses only disposable credentials.

The expanded suite includes unit, component, validation, architecture, property, contract, SQL/schema and security regression tests. Postman exercises the real background worker across three running processes. See docs/Verification.md for the current measured counts. Mutation, coverage and bounded performance checks answer different questions; none proves every defect absent. The added testing chapter explains how to run and interpret each tool.

Exercise: add a test for a business rule before changing it. For a SQL transaction rule, use a real SQL integration test. For a pure state transition, use a fast unit test. Avoid tests that merely mirror every private implementation line or overfit a particular method call sequence.

## 17 Postman as an executable demonstration

Read the code: `postman/HypermarketHub.postman_collection.json`

The collection is arranged as a scenario: authenticate, manage products, process orders, then inspect health and internal authorization. Seed-Demo creates the known Staff and Customer accounts and writes a private environment. Login scripts save access and refresh tokens into that selected environment automatically.

Collection variables hold temporary IDs such as productId, orderId, version and idempotencyKey. Environment variables hold host URLs and credentials. This separation makes the collection portable while keeping real secrets out of the committed JSON. The Example environment contains blank passwords; the generated local environment must never be committed.

Run all folders in order with a 2500 ms request delay. A pre-request script creates a unique barcode/run ID and UUID purchase key. Response tests capture product versions. Polling requests repeat their own request until the expected order state arrives or a bounded attempt count is exceeded. 202 alone is not considered successful confirmation.

Negative scenarios matter: Customer cannot create a product or fulfill an order, Staff cannot list accounts, another Customer cannot read the order, and internal endpoints reject missing service credentials. Reusing a checkout key with a changed body returns 409. The collection therefore demonstrates trust boundaries alongside the happy path.

Newman runs the same collection from the command line. Its detailed JSON reports may contain tokens and request passwords. Store them only in ignored local output. The portable project contains a sanitized verification summary instead of those raw reports.

```powershell
npm exec --yes --package=newman@6.2.1 -- newman run `
  postman/HypermarketHub.postman_collection.json `
  -e .local/HypermarketHub.local.postman_environment.json `
  --delay-request 2500
```

Exercise: rerun only a GET product after the complete collection. Then start a fresh full run and explain why it generates new synthetic products/accounts. Compare environment token state with collection operation IDs without exporting either secret set publicly.

## 18 Migrations Docker and continuous integration

Read the code: `tools/Database/Program.cs and .github/workflows/ci.yml`

Database schema changes are deployment operations. The API does not call EnsureCreated or automatically migrate production on startup. The Database tool creates missing project databases, applies numbered scripts and records each file's checksum in SchemaVersions. A changed checksum for an already-applied migration stops the deployment.

Add a new migration file instead of editing history. Inventory.002 demonstrates this by adding the Finalized flag. Each script is transactional, and the migration job should run once at a time. For a real deployment, back up first, test upgrades on staging and design forward fixes. The export command writes a current model snapshot under artifacts/schema for comparison, not a replacement migration history.

Docker packages an API's published output with the ASP.NET runtime. The API image runs under a non-root user. Compose supplies SQL Server, an administrative initialization job and the three services. Runtime services receive separate database passwords and read/write rights in their own databases. Only the initialization job gets schema-management credentials.

The Compose file is a development environment: loopback HTTP ports, SQL certificate trust and Developer Edition. Production requires trusted TLS, appropriate SQL licensing and a real secret distribution plan. Do not describe successful Compose syntax validation as proof that containers ran; the verification record distinguishes those checks.

GitHub Actions restores the locked dependency graph, builds Release, runs the full SQL suite and checks known NuGet vulnerabilities. Dependabot proposes package, action and image updates. A hosted CI run occurs only after pushing to GitHub. Local execution does not mean a GitHub workflow has already succeeded.

Exercise: find the runtime SQL connection for Inventory in compose.yaml and compare it with the initialize service's connection. Explain why the normal Inventory process should not be able to create or drop databases. Then describe how you would add and review a schema change without modifying Inventory.001.sql.

## 19 Security review and production boundaries

Read the code: `SECURITY.md`

Security is a set of verified controls and explicit assumptions. This project defends against common risks with bounded input, role policies, object ownership, signed tokens, password hashing, refresh rotation, transactional stock and secret-free committed configuration. It does not claim that adding these controls guarantees a vulnerability-free system.

Transport and deployment matter. Signing a token does not encrypt it on the network. Production requests require HTTPS, and SQL certificates must be trusted rather than blindly accepted. If TLS terminates at a proxy, configure forwarded headers only for known proxies before the scheme check. Never trust arbitrary client-provided forwarding headers as identity or network authority.

The current rate limiter is per process and IP. Multiple replicas need shared or edge enforcement. A shared NAT can also place several legitimate clients in one bucket. Internal APIs need network isolation as well as a secret. A leaked service credential would grant inventory reservation operations, so rotate it and restrict where it can be used.

Production account lifecycle needs MFA or a reviewed identity provider, password recovery, email verification, key rollover and clear revocation requirements. Pending orders need a business policy for expiration and abuse prevention. Logs and audits need retention, protected storage and stronger administrative actor attribution. These are specific next steps, not invisible completed features.

The delivery machine's SQL Server reported a 2022 RTM build. Apply current updates before storing real customer data. NuGet scanning found no known vulnerable packages at verification time, but that result covers known advisories for packages, not all application logic or host software. Arrange a security review and restore/load exercises before production.

Exercise: choose one risk and explain the control plus its limit. For example, access-token expiry bounds a disabled account's remaining access, but does not provide immediate revocation. Good engineering explanations include both facts rather than making an absolute security claim.

## 20 Study plan and portfolio presentation

Read the code: `docs/GitHub-and-CV.md`

Study the project in stages. First run the three services and complete the Postman scenario. Next trace a single checkout through API, Application, Domain and Infrastructure. Then read the concurrency and recovery tests. Finally practice stopping a dependency in a disposable environment and explaining what remains durable.

For each topic use three questions: what problem does it solve, where is it implemented, and how do the tests demonstrate the behavior? For idempotency the problem is repeated requests, the implementation is the key/hash/unique index plus Inventory reservation identity, and the tests verify a single business effect. For authorization the problem is cross-user access, the implementation combines role policies and ownership checks, and HTTP tests verify rejection.

An interview demonstration should be short and concrete. Show the ERD, sign in as Staff, receive stock, place a Customer order, replay it with the same key, then show another Customer receiving 404. Explain the crash window between two databases and why a persisted Pending order and an idempotent reservation make recovery possible.

Upload the project to a private GitHub repository only after checking staged files. Private visibility does not make credentials safe to commit. Keep the generated local environment, keys and raw Newman results out of history. The supplied ZIP is intended as the portable secret-free source bundle; local credentials stay on the original machine.

List this as an independent backend project until it is actually delivered to a client. You can truthfully describe the implemented services, roles, recovery mechanism and tests. Do not invent freelance employment, paying clients, production traffic or measured performance gains. The separate CV document contains both portfolio wording and wording appropriate after a real client engagement.

Suggested next learning work: implement a reviewed returns workflow, add inventory batches and expiry dates, or integrate an external OIDC provider. Choose one feature, define its invariants and failure cases, write meaningful tests and then build it. Extending one complete workflow teaches more than adding several unused packages.

## 21 Review fixes, domain encapsulation and validation

Read the code: `docs/Review-Changes.md`

The review was assessed against the actual source. Suggestions were implemented where they improved behavior; scope and evidence are recorded here.

| Review point | Resolution |
|---|---|
| Inventory business decisions lived in Infrastructure | Moved edit, stock adjustment, reserve, release and finalization orchestration into InventoryService in Application; InventoryStore now queries/persists and adapts transactions |
| Account was an anemic mutable entity | Private setters/factory and named lockout, success/reset, password-hash and account-status operations; direct domain tests |
| Retry synchronization | Equal jitter added to bounded exponential delays; pure RetrySchedule takes explicit time/random input; worker uses TimeProvider |
| Reverse-proxy IP handling | Forwarded headers disabled by default; explicit KnownProxies allowlist and one-hop limit; spoofing regression test |
| RSA lifetime | DI factory owns/disposes validation RSA; both signing and verification keys avoid a global provider cache retaining disposed host keys; lifecycle tests |
| Service-key validation differed | Shared fail-fast length/placeholder checks used by Sales and Inventory; random generated secrets remain mandatory |
| Locked/disabled account timing shortcut | Password verification precedes state rejection; counting-hasher tests verify control flow; this reduces an obvious discrepancy but is not a constant-time proof |
| Formatting | Compact auto-properties and consistent editor settings; no behavior changes from formatting |
| Duplicate SQL exception translation | Kept short adapter-local translations rather than a shared SQL dependency in inner layers; only expected unique/concurrency errors are translated |
| Password composition discussion | Existing 12-128 character composition policy retained as a project policy, not a claim of NIST conformance; breached-password screening and MFA remain production improvements |

Additional changes include FluentValidation request validation with field-level ProblemDetails, null/duplicate cart protection, security headers retained on exception responses, matching trace IDs, contract/property/schema/security tests, mutation testing, coverage collection, benchmarks and a bounded local load probe. The new tests found real RSA lifecycle and error-header defects while being developed.

Sorted lock acquisition reduces some deadlocks but cannot eliminate them. SQL serializable transactions, unique constraints, idempotent effects and durable retries form the correctness strategy. No "exactly once" delivery or vulnerability-free claim is made.

Identity's AuthService still orchestrates EF-backed credential/session transactions in Infrastructure through IAuthService. This deliberate compromise is documented; it has not been represented as a perfectly pure four-layer identity subsystem.

## 22 Validation from JSON to SQL

Read the code: `docs/Validation.md`

Validation is implemented in three layers. HTTP binding first converts JSON into request records. Application validators check input shape and provide field names. Domain methods enforce business invariants even when invoked without HTTP. Database constraints protect selected stored values when a writer bypasses the application.

## Trace a request

A staff member POSTs a ProductInput to Inventory. The API requires the Employee policy, then calls InventoryService.Create. InputValidation.Ensure executes ProductInputValidator. Invalid input throws InputValidationException with a dictionary such as `Price: [validation message]`. SafeExceptionHandler converts it to HTTP 400 ValidationProblemDetails. No product is created. The response traceId matches X-Trace-Id and the request log.

For valid input, Product.Create checks its own price/text invariants. The service asks IInventoryStore to persist it. InventoryStore uses EF Core; a duplicate barcode is rejected by the SQL unique index and translated to 409. A validator cannot safely replace that index because two concurrent requests can both pass a preliminary existence check.

## What each validator protects

ProductInputValidator bounds barcode, name, category and price. ProductEditValidator adds an eight-byte SQL rowversion represented by valid base64. StockInputValidator requires a nonzero bounded delta, a reason and a version. ReserveRequestValidator and CheckoutInputValidator require bounded nonempty collections, non-null children, distinct product IDs and valid positive quantities. Checkout also validates the customer's maximum accepted total. RegisterInputValidator and LoginInputValidator bound credential fields; Credentials retains the explicit email/password policy.

Nullable C# annotations do not reject malicious JSON at runtime. The collection validators therefore handle null lists and null entries before inspecting child properties. Unknown extra fields do not grant privileges because the endpoint selects the role and authenticated customer ID itself. Not every validation belongs in FluentValidation: stock availability, permissions, order state and idempotency conflicts depend on trusted runtime state.

## Run a small experiment

Use the Postman validation folder after logging in. Send a product with blank text and price -1: expect 400 and multiple field errors. Send `[null]` as checkout items: expect 400 rather than 500. Send a malformed stock version: expect 400. Then submit a correctly encoded but stale version: expect 409 because the shape is valid but the database state changed.

When adding an input field, define its nullability, length/range, normalization and business meaning. Add request-validator cases for boundaries and a domain test for its invariant. Add an API test only where binding/status/authorization behavior matters. Do not rely on frontend validation or silently coerce an invalid purchase into a different purchase.

Code: Application/Validators.cs, InputValidation.cs, WebDefaults.cs and ValidationTests.cs.

## 23 Testing: categories, commands and interpretation

Read the code: `docs/Testing.md`

Testing categories overlap: one SQL-backed HTTP test can be an integration, functional and security test at the same time. There is no finite list of "all .NET tests" and no reason to duplicate the same checks in xUnit, NUnit and MSTest. This project uses xUnit consistently, with additional tools for different questions.

## What is implemented

| Category | Question answered | Implementation |
|---|---|---|
| Unit | Does one business rule work? | Account lockout/reset, product stock and order transitions |
| Component/use case | Does application orchestration work with controlled dependencies? | InventoryService, OrderService and OrderCoordinator with small handwritten test doubles |
| Validation | Are missing, duplicate and out-of-range inputs rejected? | FluentValidation tests, including null nested items and field errors |
| Property based | Does an invariant hold over many generated inputs? | FsCheck: stock conservation, exact decimal totals, bounded jitter; 300 cases per property |
| Architecture | Do references preserve service/layer boundaries? | Assembly dependency assertions; no EF/web/Infrastructure references in Application |
| SQL integration | Does it work on the real database engine? | Fresh SQL Server databases with actual migration scripts, transactions and rowversion |
| Database/schema | Do database constraints provide defense in depth? | Constraints and three schema/ERD contract checks: every column, type, nullability, PK, FK and unique index |
| API functional | Is the HTTP status, body and authorization correct? | WebApplicationFactory hosts with real SQL Server |
| Contract | Do consumer requests and provider response shapes agree? | InventoryClient HTTP-handler tests plus real Inventory-host recovery test |
| Security regression | Are identified trust boundaries enforced? | JWT issuer/audience/expiry/signature, roles, ownership, registration, lockout, replay, proxy spoofing, rate limiting, headers |
| Concurrency | What happens when requests race? | Six reservations for one unit; duplicate idempotency keys; stale rowversion |
| Recovery/fault injection | Can a workflow resume after a dependency committed? | Lost Sales confirmation after successful Inventory reservation; transient HTTP failure retains pending work |
| End to end | Do three independent running processes work together? | 69 Postman/Newman requests: identity, catalog, stock, checkout, cancellation, fulfillment, rejection and role boundaries |
| Smoke | Are hosts and their databases reachable? | Run-Tests -Suite Smoke checks six health endpoints |
| Mutation | Would tests notice deliberately broken source? | Stryker mutates Account.cs and reports killed/surviving/no-coverage mutants |
| Microbenchmark | How much time/allocation does a tiny operation need? | BenchmarkDotNet ReserveAndRestore and CalculateRetry |
| Bounded load probe | How does the running read API respond to a small burst? | .NET LoadProbe, at most 150 requests and five workers, loopback only |
| Regression | Does a previously found defect stay fixed? | Every reproducible defect gets a permanent test; not a separate framework |
| Dependency assessment | Are known package advisories present? | NuGet vulnerability scan including transitive dependencies |

Coverage is a measurement, not another test category. The coverage collector records visited lines/branches; it cannot prove assertions are meaningful. Contract tests here are in-repository compatibility checks, not a deployed Pact broker or a complete OpenAPI breaking-change gate.

Not executed: prolonged soak/stress/spike tests, external penetration testing, cloud failover/backup-restore drills or browser/UI tests (there is no frontend). Those require a representative isolated environment and operational objectives. Do not run stress tools against a company production system as a learning exercise.

## One-time setup

Run from the repository root in PowerShell 7 with SDK 10.0.401. On the delivery machine:

```powershell
$env:DOTNET_ROOT = 'C:/Users/mehisen/Documents/Codex/.tools/dotnet'
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
dotnet --version
dotnet restore --locked-mode
```

On another machine install the SDK selected by global.json; the private path above is not portable. Prepending PATH also lets Stryker and BenchmarkDotNet find the correct SDK when they launch child processes.

## Run each suite

```powershell
# Fast: domain + application + validation + property + architecture
./scripts/Run-Tests.ps1 -Suite Fast

# Consumer contracts do not need SQL
./scripts/Run-Tests.ps1 -Suite Contract

# Development/test SQL Server only; never point this at production
$env:TEST_SQL_CONNECTION = 'Server=localhost;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
./scripts/Run-Tests.ps1 -Suite Sql
./scripts/Run-Tests.ps1 -Suite Security
./scripts/Run-Tests.ps1 -Suite All
./scripts/Run-Tests.ps1 -Suite Coverage

# More expensive optional checks
./scripts/Run-Tests.ps1 -Suite Mutation
./scripts/Run-Tests.ps1 -Suite Benchmark

# Requires all three running APIs
./scripts/Run-Tests.ps1 -Suite Smoke
./scripts/Run-E2E.ps1 -Profile Local
# With an already running Docker stack: -Profile Docker
```

SQL tests create three databases named `HH_Test_<random-guid>_<service>`, apply the committed scripts and delete those exact generated names during teardown. They do not use your HypermarketHub databases or silently fall back to EF InMemory. The SQL login needs database creation/deletion permission on a **test** instance. An interrupted process can leave test databases; inspect their exact names before any manual cleanup.

Run a single behavior while debugging:

```powershell
dotnet test tests/HypermarketHub.SqlTests --filter 'FullyQualifiedName~Concurrent_checkouts_cannot_oversell'
dotnet test tests/HypermarketHub.DomainTests --filter 'Category=Property'
```

TRX results are in TestResults. Coverage XML is nested under `TestResults/Coverage/<project>/<run-id>/coverage.cobertura.xml`. Compare reports by assembly/file; do not add percentages from overlapping assemblies. There is no dishonest blanket 100% coverage claim or production readiness gate based solely on coverage.

The latest verified run passed 223 .NET tests (19 domain/property, 142 unit/component and 62 SQL/HTTP) and 81 E2E assertions across 69 requests. Run-E2E waits for readiness, seeds the demo accounts and saves a sanitized summary; the raw report contains tokens and remains private. The optional GitHub E2E workflow runs Compose, but has not yet executed remotely.

See [Test-Coverage-Map.md](Test-Coverage-Map.md) for workflow-level evidence and [Coverage-Summary.md](Coverage-Summary.md) for the union of measured source lines. Regenerate the summary with `python tools/summarize_coverage.py` after collecting all three suites.

## Read a test

`Fifth_failure_locks_for_exactly_fifteen_minutes` arranges an account and a fixed timestamp, acts by recording five failures, then asserts the boundary just before and at expiration. No Thread.Sleep or real fifteen-minute wait is required. The inactive-account login test uses a counting password-hasher test double to prove verification occurs before rejection; it does not pretend a noisy wall-clock timing assertion proves constant-time authentication.

`Concurrent_checkouts_cannot_oversell` uses separate DbContexts and concurrent operations. It asserts exactly one success and zero remaining stock. Serializable isolation can still produce SQL deadlock 1205; the losing workflow must retry. Sorted product access reduces lock inversions but does not prove deadlocks impossible.

`Crash_after_reservation_is_recovered_without_second_deduction` deliberately commits Inventory while leaving Sales pending. It then reconstructs the coordinator and verifies one deduction and a confirmed order. This reproduces a particular crash window; it is not comprehensive chaos engineering.

## Mutation results and how to use them

Stryker changes one expression at a time and reruns relevant tests. A killed mutant makes a test fail, a survivor does not, no-coverage means its code was not reached, and ignored means the tool excluded it. Open the HTML report under `tests/HypermarketHub.DomainTests/StrykerOutput/<timestamp>/reports`.

The initial scoped run on Account.cs produced 34 mutants: 20 killed, 8 survived, 2 no-coverage and 4 ignored by Stryker's block filter; score 66.67%. Survivors were string/default-value mutations, including replaced error messages and initial values overwritten by the factory; unvisited strings belong to the simple refresh/audit records in the same file. Do not add brittle exact-message assertions just to inflate a score. Review whether a survivor affects a real requirement. The baseline break threshold is explicitly 60%, not a claim of exhaustive testing. This score covers Account.cs only, not the entire repository.

## Local load probe

First run the services and Seed-Demo. The following reads private credentials locally without printing them:

```powershell
$config = Get-Content .local/config.json | ConvertFrom-Json
$login = Invoke-RestMethod http://127.0.0.1:5101/api/v1/auth/login -Method Post -ContentType application/json -Body (@{email=$config.CustomerEmail;password=$config.CustomerPassword} | ConvertTo-Json)
$env:LOAD_ACCESS_TOKEN = $login.accessToken
try {
  dotnet run -c Release --project tools/LoadProbe -- http://127.0.0.1:5102/api/v1/products/ 50 2
} finally { Remove-Item Env:LOAD_ACCESS_TOKEN }
```

The probe warms up once, then reports status counts, elapsed time, throughput, p50 and p95. It returns a nonzero exit code for any non-200 result. A 429 usually means the shared IP window was already consumed by previous requests; wait for a new window. Never disable production rate limits to make a benchmark look better. BenchmarkDotNet measures isolated CPU operations, while this probe also includes HTTP, JWT, serialization and SQL. Neither measures realistic retail capacity or long-term memory behavior.

## 24 Workflow coverage: unit, integration and end to end

Read the code: `docs/Test-Coverage-Map.md`

The delivered suite covers the implemented business workflows at three levels. Unit tests isolate decisions and application ports. Integration tests execute actual SQL Server migrations and HTTP hosts. End-to-end tests call three separately running APIs and their background coordinator. There is no frontend, so browser automation would not test an implemented feature.

| Area | Unit / component evidence | Real SQL / HTTP evidence | Running-process E2E evidence |
|---|---|---|---|
| Identity | Account lockout/reset; password and email boundaries; request validators | Register, login, me, refresh, logout; password rehash; expired tokens; replay and family isolation | Owner/Staff/Customer login; customer registration; refresh/logout and revoked refresh rejection |
| Staff administration | Role and credential validation | Owner creates/lists/enables/disables staff; self/owner protection; missing accounts | Staff creation; customer denied staff creation/status changes |
| Product catalog | InventoryService create/edit/get/search; normalization; validation; stale version | HTTP catalog CRUD; SQL unique barcode; search and query boundaries | Create/read/edit/search; deactivate/reactivate; duplicate barcode rejected |
| Stock | Product invariants; InventoryService adjustment/ledger; capacity limits | Actual transaction rollback, rowversion and competing reservations | Receive stock; forbidden Customer adjustment/ledger; final stock conservation |
| Reservations | Stable request hash; replay/mismatch; unavailable item; tombstone; release/finalize fences | Internal HTTP reserve/release/finalize; constraints, replay, concurrent stock and compensation | Exercised through Sales worker during checkout, cancellation, fulfillment and rejection |
| Orders | Seven-state transition matrices; canonical checkout hash; ownership; malformed priced responses; decimal totals | Create/read/list/cancel/fulfill HTTP; unique idempotency key; rowversion; customer filters | Checkout/replay; foreign customer denied; cancel/fulfill; inactive, missing and insufficient products; price ceiling restoration |
| Recovery | Coordinator transient failures, callbacks and retry jitter; terminal no-op | Lost confirmation/finalization acknowledgments; actual worker receives a synthetic HTTP 503 then retries successfully | Polls durable state transitions across independently running services |
| Security / transport | Validator boundaries and credential policy | JWT signature/issuer/audience/expiry; roles; field errors; headers; proxy spoofing; rate limiting | Role and ownership denials; input rejection; unauthorized internal endpoint |
| Schema / architecture | Assembly dependency rules | Three schema contract tests compare generated ERD data with SQL columns, types, nullability, PK/FK/delete actions and unique indexes | Readiness checks verify each service reaches its own database |

Read `InventoryUseCaseTests`, `OrderStateTests`, `CredentialAndBoundaryTests` and `UseCaseTests` in the main test project. The SQL project contains `ApiWorkflowTests`, `PersistenceWorkflowTests`, `WorkerIntegrationTests`, `SchemaContractTests` and the existing concurrency/security regression classes.

## Why several layers matter

A mock store cannot prove SQL rollback. A SQL transaction test cannot prove a deployed HTTP client sends the right service key. A successful checkout cannot prove another customer's order is protected. The layers intentionally overlap on critical rules while testing different failure boundaries.

## Extend a workflow

For a returns feature, first define who may return which order and how much stock may be restored. Add domain transition and quantity tests, application failure tests, SQL uniqueness/concurrency tests, then a running-process return scenario. Add a new migration rather than rewriting an already applied migration. Regenerate the ERD and rerun schema contract tests. Do not use live production data as a fixture.

## Scope and limits

These tests cover the current backend, not every possible .NET test or future retail feature. DTO getters and framework internals do not need duplicated implementation-shaped tests. Line coverage is measured separately in [Coverage-Summary.md](Coverage-Summary.md); uncovered lines and surviving mutants remain visible. The load probe is bounded, and the mutation experiment covers Account.cs only. Remote CI, prolonged load, cloud failover and independent penetration testing have not been executed.

## Change safely

Write a failing behavioral test, make the smallest fix, rerun the affected suite, then run the full relevant checks. A schema change needs a new numbered migration, tests against fresh and upgraded staging databases, plus a rollback/forward-fix plan. Review API changes with consumers and providers. Keep secrets and Newman reports out of Git.

References: [ASP.NET Core integration testing](https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests?view=aspnetcore-10.0), [FsCheck](https://fscheck.github.io/FsCheck/), [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/), [BenchmarkDotNet](https://benchmarkdotnet.org/articles/overview.html).

## 25 Database work in a company and in the cloud

Read the code: `docs/Database-Operations.md`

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

## 26 Docker: concepts, setup and troubleshooting

Read the code: `docs/Docker-Guide.md`

## First fix the host prerequisite

On this machine Docker Desktop opens, but its engine reports `HCS_E_HYPERV_NOT_INSTALLED`, `hasNoVirtualization=true` and "No virtualization available". As a result docker info/version return HTTP 500. This is a Windows/WSL2 prerequisite failure before any project container starts.

Check Task Manager > Performance > CPU > Virtualization. If disabled, enable the appropriate virtualization option in the computer's firmware using the manufacturer's instructions. In Windows, enable Virtual Machine Platform and Windows Subsystem for Linux. Microsoft documents `wsl --install --no-distribution` as a setup route; run it from an administrator PowerShell if those features are missing, then restart Windows when requested. Save your work before restarting. On a virtual machine, the host administrator may need to expose nested virtualization.

After restarting, open Docker Desktop in Linux containers mode and run `docker info`. Continue only when it reports a working server. Do not use factory reset, delete Docker's VHDX, unregister distributions or remove volumes to fix this prerequisite. Those actions risk data loss and do not enable firmware virtualization.

References: [Microsoft WSL troubleshooting](https://learn.microsoft.com/en-us/windows/wsl/troubleshooting), [Docker Desktop virtualization troubleshooting](https://docs.docker.com/desktop/troubleshoot-and-support/troubleshoot/topics/).

## Understand what Compose starts

The SQL container has an independent named volume. It does not reuse your Windows SQL Server databases. The initialize container waits for SQL readiness, applies migrations, creates per-service runtime logins and bootstraps the Owner. The three APIs then start. An initialization job exiting with code 0 is normal; it has completed its one-time work.

An image is the packaged application; a container is a running instance; a network lets containers address each other; a volume persists data. Dockerfile builds each API with an SDK stage and runs it with the ASP.NET runtime as a non-root user. Compose adds read-only root filesystems, a writable temporary directory and reduced capabilities for APIs.

Inside Compose, Sales calls `http://inventory:8080`. Inside a container, localhost refers to that same container. On your Windows host, Postman calls ports 5101, 5102 and 5103. SQL is reachable from host development tools at `localhost,14333` and from containers as `sql:1433`.

## Run the project

Run from the repository root in PowerShell 7:

```powershell
./scripts/Stop-Local.ps1
# Only the first time; it refuses to overwrite an existing .env
./scripts/New-DockerEnvironment.ps1
docker compose config --quiet
docker compose up --build -d
docker compose ps -a
docker compose logs --tail=80 initialize
./scripts/Run-Tests.ps1 -Suite Smoke
./scripts/Seed-Demo.ps1 -Profile Docker
```

Allow SQL initialization time before smoke checks. If a check fails, inspect `docker compose logs --tail=100 sql initialize identity inventory sales` and correct the actual error before retrying. Never publish logs containing secrets. The generated .env and .secrets are excluded from Git and image build context; key files are mounted read-only at runtime.

Import `postman/HypermarketHub.postman_collection.json` and `.local/HypermarketHub.docker.postman_environment.json`. Select the Docker environment and run all folders in order with 2500 ms delay. Docker Owner and demo passwords are separate from the native local configuration. Seed-Demo remembers its synthetic Docker credentials in ignored `.local/docker-demo.json` and does not print them.

## Daily commands

```powershell
docker compose ps -a
docker compose logs --tail=100 sales
docker compose logs -f sales
# Ctrl+C exits log following, not the service
docker compose restart sales
docker compose up --build -d
docker compose down
```

Use up --build after a code change to rebuild and recreate affected services. down stops/removes this stack's containers/network while preserving its volume. Adding -v removes persistent SQL data and is not part of routine shutdown. Do not regenerate .env while reusing a volume whose logins have the previous passwords. Deleting containers does not reset stored passwords.

## Run .NET SQL tests against the container

The SDK runs tests from the host and SQL runs in Docker. The test fixture creates separate random test databases on that development engine. Load the generated SA password locally without printing it:

```powershell
$entry = Get-Content .env | Where-Object { $_ -like 'SQL_SA_PASSWORD=*' }
$password = $entry.Substring('SQL_SA_PASSWORD='.Length)
$env:TEST_SQL_CONNECTION = "Server=localhost,14333;User ID=sa;Password=$password;Encrypt=True;TrustServerCertificate=True"
try {
  ./scripts/Run-Tests.ps1 -Suite All
} finally {
  Remove-Item Env:TEST_SQL_CONNECTION
  Remove-Variable password,entry
}
```

Administrative access is required here only to create/drop disposable test databases. Runtime API containers use separate logins limited to their own database. Never use the production database host as TEST_SQL_CONNECTION.

## Development versus production

Compose uses Development mode, loopback HTTP and development SQL trust. Production needs the controls in SECURITY.md and Database-Operations.md. Container execution remains unverified because of the host prerequisite failure; see Verification.md for native results. After fixing virtualization, run this walkthrough and record the actual result.

