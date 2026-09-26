from pathlib import Path
import re
import html
from reportlab.lib import colors
from reportlab.lib.styles import getSampleStyleSheet, ParagraphStyle
from reportlab.lib.enums import TA_LEFT
from reportlab.lib.pagesizes import letter
from reportlab.platypus import SimpleDocTemplate, Paragraph, Spacer, PageBreak, Preformatted, Table, TableStyle, KeepTogether
from reportlab.graphics.shapes import Drawing, Rect, String, Line, Polygon
from reportlab.graphics import renderSVG

ROOT=Path(__file__).resolve().parents[1]
chapters=[]
def chapter(title,source,body): chapters.append((title,source,body.strip()))

chapter('Understand the business before the code','README.md and src/Sales.Domain/Order.cs', '''
HypermarketHub manages a single hypermarket's packaged goods. An employee creates a product with a unique barcode, sets its EGP price, and receives stock. A customer selects product IDs and quantities. The backend decides whether stock exists and calculates the actual price. A staff member can then fulfill the order, or an authorized person can request cancellation before fulfillment begins.

Start with three questions for every operation: who may request it, which service owns the decision, and what must remain true if the process stops halfway? For a purchase, the customer must be authenticated, Inventory owns stock and price, and retries must never deduct stock twice. These questions determine more of the architecture than the choice of a particular library.

The supported unit is a whole packaged item. Quantity 2 means two cartons, not two kilograms of a variable-weight product. Category is a label. The application does not calculate taxes, process card payments, maintain supplier invoices, track expiry lots, handle refunds or reconcile cash registers. Fulfilled means the staff workflow has committed the order to handover. Do not present this system as a complete retail ERP.

The three roles describe actual responsibilities. Customer sees their own orders. Staff operates products, stock and order fulfillment. Owner can also administer accounts. Staff and Owner may place their own orders, which is useful for assisted sales, but they do not submit another customer's ID during checkout.

Example: a carton of milk costs EGP 55 and has 10 available units. A customer requests two units and accepts a maximum total of EGP 120. Inventory reserves two units, returns a price snapshot, and Sales records EGP 110. If the price becomes EGP 65 before reservation, the EGP 130 result exceeds the customer's ceiling; the coordinator restores stock and rejects the order.

Study exercise: write the allowed sequence for receiving five units, buying two, cancelling that order and buying one for fulfillment. The available stock should end at four. Explain why cancellation after fulfillment needs a separate returns feature.
''')

chapter('Navigate the solution and the runtime','global.json and Directory.Build.props', '''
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
''')

chapter('Clean Architecture and dependency inversion','src/Sales.Application/OrderService.cs', '''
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
''')

chapter('Why three microservices and three databases','docs/Architecture.md', '''
A microservice is independently hosted and owns a business capability. Identity owns credentials and sessions. Inventory owns products, stock movements and reservations. Sales owns orders and their progression. These boundaries allow a service to change its database schema without requiring another service to join its tables.

The local environment puts three databases on one SQL Server instance. That is a development cost choice, not permission for cross-database joins. Orders.CustomerId is a logical account reference, and OrderLine.ProductId is a logical product reference. SQL cannot enforce cross-service ownership with the local foreign keys used here. The application obtains trusted product information through Inventory instead.

Sales stores product names and unit prices as snapshots. Suppose milk is renamed next month and its price changes. An existing fulfilled order must still show the name and price at reservation time. Reading the current product price for historical orders would make totals unstable. A snapshot is intentional duplication with a clear historical meaning, not a replacement for Inventory's source of truth.

Microservices introduce costs. Network calls fail independently, deployment involves several processes, configuration grows, and one SQL transaction cannot safely span the entire workflow. A modular monolith is often a sensible starting point for a small business. This project uses microservices because the requested learning goal includes independent services and distributed failure handling.

The integration uses HTTP because the workflow has one direct Inventory dependency and modest scale. There is no broker to install. At higher volume, a transactional outbox and message transport could carry work, but idempotent consumers would still be required. Adding a queue does not remove duplicate delivery or compensation problems.

Exercise: explain why Sales does not directly decrement Products.Stock. Then describe what would happen if Inventory were unavailable for one minute. The accepted order stays durable and pending, and the worker tries again later; a successful checkout response is not yet a successful stock decision.
''')

chapter('Domain models and invariants','src/Inventory.Domain/Product.cs and src/Sales.Domain/Order.cs', '''
An invariant is a condition that must remain true after an allowed domain operation. Product stock must not be negative. A price must be positive, at most EGP 1,000,000 and have no more than two decimal places. A reserved quantity must be an integer from 1 to 1000. A cart has between one and fifty distinct products. These rules are enforced before persistence.

Product uses private setters for important state. Callers edit through Create, Edit, Adjust and Reserve rather than assigning arbitrary stock. Reserve first validates product availability and quantity, then adjusts stock. If validation fails, the entity does not lose stock. SQL check constraints provide a second barrier against invalid stored values.

Order has named transitions. Pending can become Confirmed after an inventory result. A cancellation passes through CancellationPending so the system does not claim that stock has been restored before the remote operation succeeds. A staff fulfillment passes through FulfillmentPending before Inventory finalizes the reservation. Order.Cancel refuses states already committed to fulfillment.

decimal is used for money. Binary floating-point types can introduce rounding surprises in financial arithmetic. SQL stores prices as decimal(18,2). Quantity multiplied by unit price produces a deterministic order total under the defined limits. This release has no tax-rounding policy because taxes are not modeled.

RuleException carries an HTTP-oriented status as a pragmatic shared error code. A purer domain model could instead expose named domain errors and let the API map them. Here the small shared class avoids repeating error translation while keeping web-framework references out of Domain.

Exercise: inspect the tests for invalid price, negative stock and forbidden fulfillment. Change an invariant in a branch and confirm the relevant test fails. Do not write a test that merely repeats the implementation's exact expression; check observable behavior, such as preserving stock when a reservation is rejected.
''')

chapter('HTTP endpoints and dependency injection','src/Inventory.Api/Program.cs and src/BuildingBlocks.Web/WebDefaults.cs', '''
ASP.NET Core Minimal APIs bind route values, JSON records and registered services to endpoint parameters. An endpoint should translate a request into a use case and translate its result into HTTP. The Inventory create endpoint accepts ProductInput, calls InventoryService and returns 201 with a resource URL. It does not contain a SQL command or password check.

Scoped services are created once per request scope. DbContext is scoped because it tracks changes for one unit of work and is not thread safe. The background worker creates its own scope for each order; it cannot safely reuse a request's DbContext or keep one indefinitely. TokenIssuer is a singleton holding the signing key, while HttpClient is supplied through the HTTP client factory.

The middleware order matters. Exception handling surrounds the request. Security headers and a trace scope are attached. Rate limiting runs before the endpoint. Authentication creates the principal from a valid token. Authorization decides whether the principal satisfies a role policy. Only then does the protected handler execute.

HTTP 401 means authentication failed or was absent. HTTP 403 means the authenticated caller lacks a required permission. This API uses 404 for another customer's order so it does not reveal that the object exists. HTTP 409 means a conflict with current state, such as stale product version or reused idempotency key. HTTP 202 explicitly means accepted asynchronous work.

The global body limit is 64 KiB. Lists have bounded page sizes and searches have bounded lengths. These controls keep accidental or hostile requests from asking the server to materialize unlimited work. They do not replace capacity planning and load testing.

Exercise: follow a Customer attempting POST /api/v1/products. Authorization should stop the call before Create is executed. Then follow a Staff request containing an invalid price: authorization passes, but the domain rejects the input. The two failures should produce different status codes for different reasons.
''')

chapter('Authentication and password protection','src/Identity.Infrastructure/AuthService.cs', '''
Authentication establishes who a caller is. The login endpoint normalizes the email, loads an account, verifies its password and issues tokens. A password is never stored in plaintext or reversibly encrypted. ASP.NET Core PasswordHasher stores a versioned, salted PBKDF2 hash. The configured iteration count is 210,000 and successful verification can upgrade an older hash when the framework requests rehashing.

The password rule requires twelve to 128 characters, uppercase, lowercase, a digit and a symbol. This is a local policy, not a claim that complexity alone makes passwords safe. Rate limits and account lockout also matter. Five failed attempts cause a fifteen-minute lockout, and the failure counter and lock state live in SQL so restarting the process does not erase them.

Login changes occur inside a serializable transaction. This reduces races between simultaneous attempts updating the same account. Unknown emails receive a generic failure and perform a hashing operation to reduce obvious timing differences. Exact timing equality is not promised; database access and locked-account paths can still differ. The design avoids returning 'email exists' on login.

Account administration is separate from registration. The public register route hardcodes Customer regardless of an extra JSON role value. Owner creates Staff through a protected route. An Owner account is created through an offline bootstrap command using generated credentials, and an existing Owner is protected from disable through the API.

This is not a complete identity product. Email verification, password reset, MFA and password-change endpoints are not present. For public production use, a reviewed OIDC provider is a strong next step. The project is useful for understanding the underlying mechanics and trust boundaries.

Exercise: run the SQL test that submits five wrong passwords and then the correct one. Explain why the correct password still fails during the lock window, and why returning the stored password hash in an account response would be unacceptable.
''')

chapter('JWT access tokens and authorization','src/BuildingBlocks.Web/WebDefaults.cs and src/Identity.Infrastructure/TokenIssuer.cs', '''
A JWT is a signed set of claims. This application issues sub for the account ID, role for authorization and jti for token identity. The token has an issuer, audience, start time and expiry. JWT payloads are readable; they are not a place for passwords or sensitive personal information. The payload contains no email address here.

Identity signs with its RSA private key. Inventory and Sales only need the public key to validate signatures, so they cannot mint new valid access tokens with their normal configuration. The validator requires RS256 and checks signature, issuer, audience and expiry. This avoids accepting a token merely because it looks like JSON with a role field.

The token is valid for ten minutes with fifteen seconds of clock tolerance. A principal's role is a snapshot at issuance. Disabling the account prevents future login and refresh, but an existing access token can remain usable until its short expiry. Immediate revocation would require introspection, a denylist or a different identity architecture. Logout is therefore not a promise to invalidate every issued JWT immediately.

Role checks and ownership checks solve different problems. Staff may access all orders. Customer may access only the order whose CustomerId equals their validated sub. A UUID makes an ID hard to guess but is not an authorization check. The order service returns 404 if a customer targets another account's order.

The requested basic authentication capability is implemented with login and bearer tokens. HTTP Basic, which repeatedly sends a username and password, is not enabled. Every API request outside local Development/Testing must use HTTPS. Token signing protects authenticity; TLS protects transport confidentiality.

Exercise: decode a test token locally without modifying it and identify its claims. Then alter role to Owner and send it. Signature validation should reject the tampered token with 401. Never use a real token on a third-party decoder site.
''')

chapter('Refresh token rotation and replay detection','src/Identity.Domain/Account.cs and src/Identity.Infrastructure/AuthService.cs', '''
Access tokens are short lived, while a refresh token lets a client obtain a new pair without repeatedly sending its password. HypermarketHub generates 48 random bytes and returns them as a base64 secret. SQL stores only a SHA-256 token hash. The secret has high entropy, so a fast hash is appropriate for lookup; this differs from a human-chosen password, which needs expensive password hashing.

Each refresh session belongs to an account and a family. On refresh, the old session is marked revoked and a new session is inserted with the same family ID, inside one serializable transaction. The client must replace both saved token values. Reusing the previous refresh token is treated as a possible theft signal and revokes the entire family, including a successor token.

Rotation means a lost refresh response is awkward. If the server committed the rotation but the client never received the new secret, blindly retrying the old secret triggers replay protection. Reauthentication is the safe recovery in this implementation. A production identity provider may offer more elaborate reuse-detection policies, but that tradeoff must be deliberate.

Refresh sessions expire seven days after issuance. Rotation issues another seven-day session, so this implementation has no absolute family lifetime. Revoked records remain useful for replay detection. Deleting them immediately would prevent the server from connecting a reused token to its family. A retention policy must preserve the security window before cleaning old records.

Logout finds the presented refresh secret by its hash and revokes the family. It is idempotent for missing sessions and returns no token details. Account disable revokes all that account's refresh sessions. Neither action changes the already-issued access-token expiration behavior explained in the previous chapter.

Exercise: login, refresh once, then attempt to refresh using the first secret. Next try the second secret. Both refresh attempts should fail after replay detection. This behavior is covered by a real SQL integration test rather than only a mocked token store.
''')

chapter('EF Core and SQL Server persistence','src/Inventory.Infrastructure/InventoryDb.cs and sql/', '''
EF Core maps C# entities to SQL tables and tracks changes within a DbContext. The configuration defines primary keys, foreign keys, maximum lengths, decimal precision, indexes and rowversion columns. Business validation runs before writing, while SQL constraints remain the final barrier when data reaches the database.

Read-only listings use AsNoTracking to avoid unnecessary change tracking. Queries are filtered and paginated before materialization, so the database performs the work. The list API caps page sizes. Sales includes order lines and events when loading an aggregate for transitions. AsSplitQuery avoids a large cartesian result when two child collections are included.

Unique indexes protect decisions that cannot rely on an earlier 'does it exist?' query. Two requests might both observe that a barcode is absent. Only the unique index can decide which insert succeeds. The adapter translates a duplicate key into a 409 response. The same principle is used for normalized emails, refresh hashes and checkout idempotency.

Stock changes and their movement record are saved together. If one fails, the unit of work rolls back. The application does not log sensitive EF parameter values. LINQ input values are sent as SQL parameters rather than concatenated into a command string. The separate migration tool strictly validates database prefixes before using them as identifiers.

A useful EF detail appears in OrderEvent. Domain code assigns its GUID before adding it to a loaded order's collection. The mapping uses ValueGeneratedNever so EF treats that new child as an insert rather than assuming a generated non-default key identifies an existing row. The recovery integration test exposed this mistake during development and now guards the workflow.

Exercise: open Inventory.001.sql and find the barcode index, price precision and stock check constraint. Then compare them with InventoryDb. Explain why SQLite or EF InMemory would not validate SQL Server rowversion and locking behavior accurately.
''')

chapter('Concurrency and preventing overselling','src/Inventory.Application/InventoryService.cs', '''
Concurrency means operations overlap. Imagine two customers each buying the last milk carton. A naive implementation reads stock 1 twice, then both requests subtract one. An in-memory lock in one API process would not protect another process or a direct database writer. The database must participate in the invariant.

Reserve opens a serializable transaction, checks the reservation ID and loads products in deterministic ID order. It validates every item, adjusts stock, records movements and stores the reservation snapshot before committing. If any item is unavailable, disposing the transaction rolls back earlier changes. A multi-item cart therefore cannot silently become a partial order.

Serializable isolation can block concurrent transactions and can produce deadlocks. The system does not claim every request always succeeds on its first attempt. The worker retries failed operations later using the same reservation ID. The concurrency test asserts that exactly one successful reservation can consume the last unit, not that all competitors receive the same error type.

Employee editing uses optimistic concurrency as well. A product response contains a base64 rowversion. The employee sends that version with an edit or stock correction. The adapter compares it and EF also checks it in the update. A conflict tells the caller to reload, inspect current data and decide again rather than overwriting a colleague's changes.

The stock capacity is ten million units per product. A positive receipt counts cancellable reservations too, leaving room for their possible return. Finalized sales stop consuming that cancellation allowance. This avoids accepting a receipt that makes a later cancellation impossible due to capacity overflow.

Exercise: create one unit of stock and launch competing reservations. Verify the persisted stock is zero and only one reservation succeeded. Next load the product in two clients, change it in the first and submit the old version in the second. Expect a conflict rather than a silent lost update.
''')

chapter('Idempotency and request identity','src/Sales.Application/OrderService.cs and src/Sales.Infrastructure/OrderStore.cs', '''
An idempotent operation can be retried without repeating its business effect. HTTP clients retry after timeouts, users double-click and mobile connections drop. None of those events prove that the first request failed on the server. A purchase endpoint therefore needs a stable identity for the customer's intended operation.

Checkout requires a non-empty UUID in Idempotency-Key. Sales combines it with the authenticated CustomerId in a unique database index. The application sorts items and hashes a canonical representation of product IDs, quantities and the maximum total. The same key and same body return the existing order. The same key with a changed body produces a 409 conflict.

The uniqueness constraint closes a race that an application-level lookup cannot close alone. If simultaneous requests both attempt insertion, one wins. The loser clears failed tracked entities and loads the existing order, then verifies its request hash. Different customers have separate key namespaces; one customer cannot reuse a key to access another customer's order.

Inventory independently implements idempotency using the order ID as its reservation ID. It also checks a canonical item hash. If a reservation already exists, it returns the stored original prices without subtracting stock again. This protects the boundary between two databases, not merely the browser-to-Sales boundary.

Idempotency does not prevent deliberate multiple purchases with different keys. Fraud limits, unpaid reservation expiry and payment controls are separate business concerns. A system should not advertise idempotency as a complete anti-abuse mechanism.

```http
Idempotency-Key: 30c677de-9ccb-45b1-82c6-8e62a3f4b7d5
```

Exercise: send the same checkout twice with the same key. Record that both response IDs match. Change quantity but keep the key and expect 409. Finally change the key and explain why a second order is now valid behavior.
''')

chapter('The persisted saga and crash recovery','src/Sales.Application/OrderService.cs and src/Sales.Api/RecoveryWorker.cs', '''
A saga is a sequence of local transactions coordinated into a business workflow. There is no transaction spanning the Sales and Inventory databases. Sales first commits a Pending order and returns 202. The background coordinator later asks Inventory to reserve stock, then records Confirmed or Rejected in Sales.

The dangerous moment is between two commits. Inventory may commit stock and the Sales process may stop before saving Confirmed. If recovery created a fresh reservation identity, the customer could lose stock twice. Instead the restarted worker uses the same order ID. Inventory returns the existing snapshot, and Sales completes its own transaction safely.

The Orders table is the durable work source. Pending states are indexed with NextAttemptAt. The worker polls every two seconds, takes up to fifty due IDs and creates a fresh dependency-injection scope for each one. On failure it records another attempt and delays subsequent work with equal-jitter exponential backoff capped at sixty seconds. Restarting a process does not erase these records.

This provides at-least-once attempts and idempotent effects, not exactly-once network delivery. Two workers can select the same order; Inventory idempotency protects stock, and Sales rowversion prevents one stale transition overwriting another. One Sales replica is recommended initially because there is no work lease or partition strategy to avoid duplicate effort at scale.

OrderEvents are persisted audit entries. They are not messages published to a broker and not a full event-sourced model. Adding email or payment integration later should use a transactional outbox or another durable dispatch mechanism so a committed order cannot lose its notification during a crash.

Exercise: inspect Crash_after_reservation_is_recovered_without_second_deduction. It deliberately commits Inventory and leaves Sales Pending, then runs the coordinator. Explain why this test is more meaningful than asserting only that an HTTP method was called once.
''')

chapter('Cancellation compensation and fulfillment','src/Inventory.Application/InventoryService.cs and src/Sales.Domain/Order.cs', '''
Cancellation is a request to undo the stock effect, not a simple status assignment. Sales persists CancellationPending and the worker calls Inventory release. Inventory restores every line and records positive stock movements in one transaction. Only after that succeeds does Sales become Cancelled. Repeated release calls detect Released and do not add the stock again.

Messages can arrive out of order even without a broker. A cancellation might reach Inventory before a delayed reserve call. Release therefore creates a released reservation even when none exists. This empty record is a tombstone: a late reserve sees it and refuses to deduct stock. Deleting the tombstone too early would reopen the race.

An over-budget reservation uses the same compensation mechanism. Sales records a failure reason and CancellationPending, releases Inventory, and then becomes Rejected. This is different from an out-of-stock rejection: in the latter case Inventory's transaction never committed any deduction, so compensation is unnecessary.

Fulfillment has its own durable boundary. A Staff request moves Confirmed to FulfillmentPending. From that point cancellation is forbidden. The worker finalizes Inventory's reservation, then records Fulfilled. Finalization is idempotent and prevents any later release from putting already-sold goods back into available stock. It also removes those units from the capacity reserved for potential cancellation.

Concurrent cancel and fulfill requests are serialized by Sales rowversion checks. One transition can win; a stale competing save conflicts. The losing operation must not perform its remote effect before its own intent is durable. That is why the endpoint persists intent and the worker does the remote work afterward.

Exercise: distinguish Pending, Confirmed, FulfillmentPending and Fulfilled in your own words. Then explain why a return after handover should create a reviewed return transaction with its own stock movement and financial implications, rather than reuse Cancel.
''')

chapter('Logging health and operational diagnosis','src/BuildingBlocks.Web/WebDefaults.cs and docs/Runbook.md', '''
Serilog writes structured JSON events. A message template such as 'Order {OrderId} will be retried' preserves OrderId as a searchable field rather than hiding it inside an interpolated string. Each host adds its service name. HTTP requests include status and elapsed time, and a trace ID is attached to the response and logging scope.

The trace ID connects a client's error report with server activity. .NET HTTP instrumentation can propagate the W3C trace context across calls. This project does not deploy an OpenTelemetry collector, metrics backend or distributed-trace dashboard. Trace identifiers and JSON logs are a useful foundation, but they are not a complete observability platform.

Sensitive payloads are deliberately not logged. Passwords, authorization headers and refresh secrets must stay out of logs and public reports. Unexpected errors return a generic message. The worker records an exception type and order identifier so an operator can inspect configuration and state without automatically publishing exception text containing data.

Liveness says the web process responds. Readiness checks its database connection. Sales readiness does not guarantee Inventory availability or that every order has finished. Durable asynchronous systems need business-level monitoring: old pending records, repeated attempts, failed login patterns and unusual stock adjustments.

In a local run inspect .local/Sales.log and query pending Orders ordered by CreatedAt. First confirm Inventory readiness and key/URL configuration. Do not 'fix' an incident by changing an order status directly in SQL; the stock effect may disagree. Recovery should resume the coordinator or apply a reviewed business repair.

Exercise: temporarily stop Inventory in a disposable environment, submit an order and observe Pending. Restart Inventory and watch it become Confirmed. Explain why logs should contain the order ID but not the customer's bearer token. Do this after the normal happy-path demonstration so you understand the expected flow first.
''')

chapter('Testing behavior at several boundaries','tests/HypermarketHub.Tests and tests/HypermarketHub.SqlTests', '''
Unit tests execute domain rules without web hosts or SQL. They validate money, quantity, stock and state transitions quickly. Use-case tests inject small adapters to simulate inventory failure, unavailability and ownership. The architecture test checks that Domain assemblies do not reference EF Core, ASP.NET Core or Infrastructure assemblies.

Integration tests use an actual SQL Server. The fixture generates unique HH_Test databases, applies the committed migration scripts and creates temporary signing keys. It does not use EF InMemory as a substitute. Tests exercise unique constraints, serializable transactions, rowversion and persisted refresh-token behavior that a fake database would not reproduce.

WebApplicationFactory hosts the actual API pipeline in memory while using those real databases. Tests verify 401/403 responses, customer-only registration, token tampering and cross-customer 404 behavior. This catches missing authorization metadata that a service-level unit test could miss.

The fixture deletes only its generated database names after checking their exact naming pattern. TEST_SQL_CONNECTION must be configured; otherwise the suite fails clearly. It does not silently skip essential database tests. CI supplies a temporary SQL Server container and uses only disposable credentials.

The expanded suite includes unit, component, validation, architecture, property, contract, SQL/schema and security regression tests. Postman exercises the real background worker across three running processes. See docs/Verification.md for the current measured counts. Mutation, coverage and bounded performance checks answer different questions; none proves every defect absent. The added testing chapter explains how to run and interpret each tool.

Exercise: add a test for a business rule before changing it. For a SQL transaction rule, use a real SQL integration test. For a pure state transition, use a fast unit test. Avoid tests that merely mirror every private implementation line or overfit a particular method call sequence.
''')

chapter('Postman as an executable demonstration','postman/HypermarketHub.postman_collection.json', '''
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
''')

chapter('Migrations Docker and continuous integration','tools/Database/Program.cs and .github/workflows/ci.yml', '''
Database schema changes are deployment operations. The API does not call EnsureCreated or automatically migrate production on startup. The Database tool creates missing project databases, applies numbered scripts and records each file's checksum in SchemaVersions. A changed checksum for an already-applied migration stops the deployment.

Add a new migration file instead of editing history. Inventory.002 demonstrates this by adding the Finalized flag. Each script is transactional, and the migration job should run once at a time. For a real deployment, back up first, test upgrades on staging and design forward fixes. The export command writes a current model snapshot under artifacts/schema for comparison, not a replacement migration history.

Docker packages an API's published output with the ASP.NET runtime. The API image runs under a non-root user. Compose supplies SQL Server, an administrative initialization job and the three services. Runtime services receive separate database passwords and read/write rights in their own databases. Only the initialization job gets schema-management credentials.

The Compose file is a development environment: loopback HTTP ports, SQL certificate trust and Developer Edition. Production requires trusted TLS, appropriate SQL licensing and a real secret distribution plan. Do not describe successful Compose syntax validation as proof that containers ran; the verification record distinguishes those checks.

GitHub Actions restores the locked dependency graph, builds Release, runs the full SQL suite and checks known NuGet vulnerabilities. Dependabot proposes package, action and image updates. A hosted CI run occurs only after pushing to GitHub. Local execution does not mean a GitHub workflow has already succeeded.

Exercise: find the runtime SQL connection for Inventory in compose.yaml and compare it with the initialize service's connection. Explain why the normal Inventory process should not be able to create or drop databases. Then describe how you would add and review a schema change without modifying Inventory.001.sql.
''')

chapter('Security review and production boundaries','SECURITY.md', '''
Security is a set of verified controls and explicit assumptions. This project defends against common risks with bounded input, role policies, object ownership, signed tokens, password hashing, refresh rotation, transactional stock and secret-free committed configuration. It does not claim that adding these controls guarantees a vulnerability-free system.

Transport and deployment matter. Signing a token does not encrypt it on the network. Production requests require HTTPS, and SQL certificates must be trusted rather than blindly accepted. If TLS terminates at a proxy, configure forwarded headers only for known proxies before the scheme check. Never trust arbitrary client-provided forwarding headers as identity or network authority.

The current rate limiter is per process and IP. Multiple replicas need shared or edge enforcement. A shared NAT can also place several legitimate clients in one bucket. Internal APIs need network isolation as well as a secret. A leaked service credential would grant inventory reservation operations, so rotate it and restrict where it can be used.

Production account lifecycle needs MFA or a reviewed identity provider, password recovery, email verification, key rollover and clear revocation requirements. Pending orders need a business policy for expiration and abuse prevention. Logs and audits need retention, protected storage and stronger administrative actor attribution. These are specific next steps, not invisible completed features.

The delivery machine's SQL Server reported a 2022 RTM build. Apply current updates before storing real customer data. NuGet scanning found no known vulnerable packages at verification time, but that result covers known advisories for packages, not all application logic or host software. Arrange a security review and restore/load exercises before production.

Exercise: choose one risk and explain the control plus its limit. For example, access-token expiry bounds a disabled account's remaining access, but does not provide immediate revocation. Good engineering explanations include both facts rather than making an absolute security claim.
''')

chapter('Study plan and portfolio presentation','docs/GitHub-and-CV.md', '''
Study the project in stages. First run the three services and complete the Postman scenario. Next trace a single checkout through API, Application, Domain and Infrastructure. Then read the concurrency and recovery tests. Finally practice stopping a dependency in a disposable environment and explaining what remains durable.

For each topic use three questions: what problem does it solve, where is it implemented, and how do the tests demonstrate the behavior? For idempotency the problem is repeated requests, the implementation is the key/hash/unique index plus Inventory reservation identity, and the tests verify a single business effect. For authorization the problem is cross-user access, the implementation combines role policies and ownership checks, and HTTP tests verify rejection.

An interview demonstration should be short and concrete. Show the ERD, sign in as Staff, receive stock, place a Customer order, replay it with the same key, then show another Customer receiving 404. Explain the crash window between two databases and why a persisted Pending order and an idempotent reservation make recovery possible.

Upload the project to a private GitHub repository only after checking staged files. Private visibility does not make credentials safe to commit. Keep the generated local environment, keys and raw Newman results out of history. The supplied ZIP is intended as the portable secret-free source bundle; local credentials stay on the original machine.

List this as an independent backend project until it is actually delivered to a client. You can truthfully describe the implemented services, roles, recovery mechanism and tests. Do not invent freelance employment, paying clients, production traffic or measured performance gains. The separate CV document contains both portfolio wording and wording appropriate after a real client engagement.

Suggested next learning work: implement a reviewed returns workflow, add inventory batches and expiry dates, or integrate an external OIDC provider. Choose one feature, define its invariants and failure cases, write meaningful tests and then build it. Extending one complete workflow teaches more than adding several unused packages.
''')

# Append the maintained practical guides so the PDF stays aligned with the repo.
for title, file in [
    ('Review fixes, domain encapsulation and validation', 'docs/Review-Changes.md'),
    ('Validation from JSON to SQL', 'docs/Validation.md'),
    ('Testing: categories, commands and interpretation', 'docs/Testing.md'),
    ('Database work in a company and in the cloud', 'docs/Database-Operations.md'),
    ('Docker: concepts, setup and troubleshooting', 'docs/Docker-Guide.md')]:
    body = (ROOT/file).read_text(encoding='utf-8').split('\n', 1)[1]
    chapter(title, file, body)

styles=getSampleStyleSheet()
styles.add(ParagraphStyle(name='BodyGuide',fontName='Helvetica',fontSize=10.5,leading=14.6,spaceAfter=8,textColor=colors.HexColor('#263445')))
styles.add(ParagraphStyle(name='ChapterGuide',fontName='Helvetica-Bold',fontSize=21,leading=25,spaceAfter=15,textColor=colors.HexColor('#12283e')))
styles.add(ParagraphStyle(name='SmallGuide',fontName='Helvetica',fontSize=8.5,leading=12,spaceAfter=12,textColor=colors.HexColor('#506175')))
styles.add(ParagraphStyle(name='CodeGuide',fontName='Courier',fontSize=8,leading=11,backColor=colors.HexColor('#f1f4f7'),borderPadding=8,spaceBefore=4,spaceAfter=12))
styles.add(ParagraphStyle(name='CoverGuide',fontName='Helvetica-Bold',fontSize=34,leading=39,textColor=colors.HexColor('#12283e'),spaceAfter=18))
styles.add(ParagraphStyle(name='SubGuide',fontName='Helvetica-Bold',fontSize=14,leading=19,spaceBefore=8,spaceAfter=8,keepWithNext=True,textColor=colors.HexColor('#116b6b')))
styles.add(ParagraphStyle(name='TableGuide',fontName='Helvetica',fontSize=8.5,leading=11.5,textColor=colors.HexColor('#263445')))

def para(s,style='BodyGuide'):
    s=html.escape(s)
    s=re.sub(r'`([^`]+)`',r'<font name="Courier">\1</font>',s)
    s=re.sub(r'\*\*([^*]+)\*\*',r'<b>\1</b>',s)
    s=re.sub(r'\[([^\]]+)\]\((https?://[^)]+)\)',r'<link href="\2" color="#116b6b">\1</link>',s)
    return Paragraph(s,styles[style])
def content(body):
    result=[]
    for i,chunk in enumerate(body.split('```')):
        if i%2:
            lines=chunk.strip().splitlines()[1:]
            result.append(Preformatted('\n'.join(lines),styles['CodeGuide'],maxLineLength=86))
        else:
            for block in chunk.strip().split('\n\n'):
                block=block.strip()
                if not block: continue
                if block.startswith('|'):
                    if result and isinstance(result[-1],Paragraph):result[-1].keepWithNext=False
                    rows=[]
                    for row in block.splitlines():
                        cells=[c.strip() for c in row.strip('|').split('|')]
                        if all(re.fullmatch(r'[-: ]+',c or '-') for c in cells):continue
                        rows.append([para(c,'TableGuide') for c in cells])
                    widths={2:[150,366],3:[95,150,271],4:[75,125,145,171]}.get(len(rows[0]))
                    table=Table(rows,colWidths=widths,repeatRows=1,hAlign='LEFT')
                    table.setStyle(TableStyle([('VALIGN',(0,0),(-1,-1),'TOP'),('BACKGROUND',(0,0),(-1,0),colors.HexColor('#e5eef5')),('ROWBACKGROUNDS',(0,1),(-1,-1),[colors.white,colors.HexColor('#f5f7fa')]),('LEFTPADDING',(0,0),(-1,-1),6),('RIGHTPADDING',(0,0),(-1,-1),6),('TOPPADDING',(0,0),(-1,-1),5),('BOTTOMPADDING',(0,0),(-1,-1),5)]))
                    result.extend([table,Spacer(1,12)])
                elif block.startswith('## '):result.append(para(block.lstrip('# '),'SubGuide'))
                else:result.append(para(block.replace('\n',' ')))
    return result

def topology():
    d=Drawing(470,255)
    boxes=[(10,135,'Identity','Accounts and sessions'),(170,135,'Inventory','Products and stock'),(330,135,'Sales','Orders and recovery')]
    for x,y,name,sub in boxes:
        d.add(Rect(x,y,140,64,rx=7,fillColor=colors.HexColor('#e9f1f7'),strokeColor=colors.HexColor('#7b98ae')))
        d.add(String(x+70,y+41,name,textAnchor='middle',fontName='Helvetica-Bold',fontSize=13))
        d.add(String(x+70,y+20,sub,textAnchor='middle',fontSize=9))
        d.add(Line(x+70,y,x+70,93,strokeColor=colors.HexColor('#517288')))
        d.add(Rect(x+5,40,130,53,rx=4,fillColor=colors.HexColor('#f3f5f7'),strokeColor=colors.HexColor('#97a7b6')))
        d.add(String(x+70,70,name+' database',textAnchor='middle',fontSize=10))
        d.add(String(x+70,54,'SQL Server',textAnchor='middle',fontSize=9))
    d.add(Line(400,214,240,214,strokeColor=colors.HexColor('#237d7b')))
    d.add(Line(400,199,400,214,strokeColor=colors.HexColor('#237d7b')))
    d.add(Line(240,214,240,199,strokeColor=colors.HexColor('#237d7b')))
    d.add(Polygon([236,203,244,203,240,196],fillColor=colors.HexColor('#237d7b'),strokeColor=None))
    d.add(String(312,230,'Authenticated inventory commands',textAnchor='middle',fontSize=9))
    return d

def erd():
    d=Drawing(960,660)
    groups=[(10,'IDENTITY',[
      ('Accounts',['PK Id','UK Email','Role, Active, PasswordHash','FailedAttempts, LockedUntil','Version rowversion']),
      ('RefreshSessions',['PK Id, FK AccountId','FamilyId, UK TokenHash','ExpiresAt, RevokedAt']),
      ('SecurityEvents',['PK Id, AccountId (logical)','Action, CreatedAt'])]),
      (330,'INVENTORY',[
      ('Products',['PK Id, UK Barcode','Name, Category, Price','Stock, Active, Version']),
      ('StockMovements',['PK Id, FK ProductId','Delta, Reason, ActorId','CreatedAt']),
      ('Reservations',['PK Id = OrderId (logical)','RequestHash, Released','Finalized']),
      ('ReservationLine',['PK Id, FK ReservationId','FK ProductId, ProductName','UnitPrice, Quantity'])]),
      (650,'SALES',[
      ('Orders',['PK Id, CustomerId (logical)','UK CustomerId + IdempotencyKey','Status, RequestHash, MaximumTotal','Total, Currency, FailureReason','Attempts, NextAttemptAt, Version']),
      ('OrderLine',['PK Id, FK OrderId','ProductId (logical), ProductName','UnitPrice, Quantity']),
      ('OrderEvent',['PK Id, FK OrderId','Action, CreatedAt'])])]
    positions={}
    for x,label,entities in groups:
        d.add(Rect(x,15,300,630,rx=10,fillColor=colors.HexColor('#f4f7fa'),strokeColor=colors.HexColor('#bccbd7')))
        d.add(String(x+16,620,label,fontName='Helvetica-Bold',fontSize=16,fillColor=colors.HexColor('#17354e')))
        y=583
        for name,fields in entities:
            h=37+len(fields)*16
            d.add(Rect(x+16,y-h,267,h,rx=4,fillColor=colors.white,strokeColor=colors.HexColor('#94a9ba')))
            d.add(String(x+27,y-21,name,fontName='Helvetica-Bold',fontSize=13))
            for j,field in enumerate(fields):d.add(String(x+27,y-44-j*16,field,fontSize=10))
            positions[name]=(x+16,y-h,x+283,y)
            y-=h+20
    d.add(String(480,0,'Solid connectors = local foreign keys. Cross-service IDs are logical references.',textAnchor='middle',fontSize=11))
    for parent,child in [('Accounts','RefreshSessions'),('Products','StockMovements'),('Reservations','ReservationLine'),('Orders','OrderLine'),('OrderLine','OrderEvent')]:
        if parent=='OrderLine':continue
        a=positions[parent];b=positions[child];x=a[0]+130
        d.add(Line(x,a[1],x,b[3],strokeColor=colors.HexColor('#237d7b'),strokeWidth=1.4))
        d.add(String(x+5,(a[1]+b[3])/2-3,'1 : N',fontSize=8))
    # Additional relationships run beside the boxes, preserving text space.
    for parent,child,offset in [('Products','ReservationLine',6),('Orders','OrderEvent',6)]:
        a=positions[parent];b=positions[child];x=a[0]-offset
        d.add(Line(a[0],a[1]+15,x,a[1]+15,strokeColor=colors.HexColor('#237d7b')))
        d.add(Line(x,a[1]+15,x,b[3]-15,strokeColor=colors.HexColor('#237d7b')))
        d.add(Line(x,b[3]-15,b[0],b[3]-15,strokeColor=colors.HexColor('#237d7b')))
    return d

def footer(canvas,doc):
    canvas.setFont('Helvetica',8)
    canvas.setFillColor(colors.HexColor('#607286'))
    canvas.drawString(48,29,'HypermarketHub  |  Engineering study guide')
    canvas.drawRightString(564,29,str(doc.page))

def compact_erd():
    d=Drawing(510,410)
    groups=[(0,'IDENTITY',[
        ('Accounts',['PK Id, UK Email','Role, Active, Version']),
        ('RefreshSessions',['PK Id, FK AccountId','FamilyId, UK TokenHash']),
        ('SecurityEvents',['PK Id, AccountId*','Action, CreatedAt'])]),
        (172,'INVENTORY',[
        ('Products',['PK Id, UK Barcode','Price, Stock, Version']),
        ('StockMovements',['PK Id, FK ProductId','Delta, Reason, ActorId*']),
        ('Reservations',['PK Id = OrderId*','Released, Finalized']),
        ('ReservationLine',['PK Id, FK ReservationId','FK ProductId, Quantity'])]),
        (344,'SALES',[
        ('Orders',['PK Id, CustomerId*','IdempotencyKey, Status']),
        ('OrderLine',['PK Id, FK OrderId','ProductId*, UnitPrice']),
        ('OrderEvent',['PK Id, FK OrderId','Action, CreatedAt'])])]
    pos={}
    for x,title,entities in groups:
        d.add(Rect(x,30,164,375,rx=5,fillColor=colors.HexColor('#f4f7fa'),strokeColor=colors.HexColor('#bccbd7')))
        d.add(String(x+12,384,title,fontName='Helvetica-Bold',fontSize=10))
        y=365
        for name,fields in entities:
            d.add(Rect(x+10,y-65,146,65,rx=3,fillColor=colors.white,strokeColor=colors.HexColor('#94a9ba')))
            d.add(String(x+17,y-18,name,fontName='Helvetica-Bold',fontSize=10))
            for j,field in enumerate(fields):d.add(String(x+17,y-36-j*13,field,fontName='Helvetica',fontSize=8.5))
            pos[name]=(x+10,y-65,x+156,y)
            y-=85
    for parent,child in [('Accounts','RefreshSessions'),('Products','StockMovements'),('Reservations','ReservationLine'),('Orders','OrderLine')]:
        a=pos[parent];b=pos[child];x=a[0]+73
        d.add(Line(x,a[1],x,b[3],strokeColor=colors.HexColor('#237d7b')))
        d.add(String(x+4,(a[1]+b[3])/2-3,'1:N',fontName='Helvetica',fontSize=8))
    for parent,child in [('Products','ReservationLine'),('Orders','OrderEvent')]:
        a=pos[parent];b=pos[child];x=a[0]-5
        for line in [Line(a[0],a[1]+12,x,a[1]+12),Line(x,a[1]+12,x,b[3]-12),Line(x,b[3]-12,b[0],b[3]-12)]:
            line.strokeColor=colors.HexColor('#237d7b');d.add(line)
    d.add(String(255,10,'* Logical reference; no SQL foreign key',textAnchor='middle',fontName='Helvetica',fontSize=9))
    return d

def build():
    out=ROOT/'docs';out.mkdir(exist_ok=True)
    story=[Spacer(1,88),para('HypermarketHub','CoverGuide'),para('Backend engineering study guide','ChapterGuide'),
        para('A practical walkthrough of .NET 10, Clean Architecture, SQL Server, secure identity and recoverable inventory workflows.'),Spacer(1,25),
        para('Read this guide alongside the source code. Each chapter names the files to inspect, explains the implemented behavior and ends with a concrete learning exercise. The project is an English-language portfolio reference for a hypermarket backend.'),
        Spacer(1,24),para('Delivery edition  |  26 September 2026','SmallGuide'),
        para('Revised edition: validation, domain refactoring, extensive testing, Docker operations and company/cloud database workflows. See docs/Verification.md for the current executed evidence.','SmallGuide'),PageBreak(),
        para('Reading map','ChapterGuide')]
    for i,(title,_,_) in enumerate(chapters,1):story.append(para(f'{i:02d}   {title}'))
    story.extend([PageBreak(),para('System map','ChapterGuide'),para('Three independently hosted services own three SQL Server databases. Sales uses authenticated HTTP to coordinate Inventory; there are no cross-service table joins.'),topology(),Spacer(1,15),
        para('A customer request is durable before a remote inventory effect begins. The order coordinator retries pending work after failures. Inventory uses stable order identifiers to make reserve, release and finalization safe to repeat.'),
        para('Domain and Application hold the inward-facing contracts and decisions. Infrastructure contains EF Core and network adapters. API constructs the service and applies authentication and authorization at its HTTP boundary.'),
        PageBreak(),para('Entity relationship overview','ChapterGuide')])
    story.append(compact_erd())
    story.extend([Spacer(1,15),para('Accounts, RefreshSessions and SecurityEvents belong to Identity. Products, StockMovements, Reservations and ReservationLine belong to Inventory. Orders, OrderLine and OrderEvent belong to Sales.'),
        para('The full-size editable diagram is docs/ERD.svg. docs/Architecture.md also contains Mermaid diagrams. SQL scripts define exact types and constraints; each database additionally has a SchemaVersions deployment ledger.'),
        para('A logical reference records an ID owned by another service. It intentionally has no cross-database foreign key. Product names and prices in an order are historical snapshots.'),PageBreak()])
    for i,(title,source,body) in enumerate(chapters,1):
        story.append(para(f'{i:02d}  {title}','ChapterGuide'))
        story.append(para('Read the code: '+source,'SmallGuide'))
        story.extend(content(body));story.append(PageBreak())
    story.extend([para('Further reading','ChapterGuide'),para('These official references support further study. The preceding explanations describe the actual HypermarketHub implementation, including its deliberate simplifications.'),
        para('Microsoft .NET 10 downloads and release information'),para('https://dotnet.microsoft.com/en-us/download/dotnet/10.0','SmallGuide'),
        para('ASP.NET Core authentication and authorization'),para('https://learn.microsoft.com/en-us/aspnet/core/fundamentals/minimal-apis/security?view=aspnetcore-10.0','SmallGuide'),
        para('EF Core concurrency and transactions'),para('https://learn.microsoft.com/en-us/ef/core/saving/concurrency','SmallGuide'),para('https://learn.microsoft.com/en-us/ef/core/saving/transactions','SmallGuide'),
        para('Microservice data ownership'),para('https://learn.microsoft.com/en-us/dotnet/architecture/microservices/architect-microservice-container-applications/data-sovereignty-per-microservice','SmallGuide'),
        para('Serilog ASP.NET Core integration'),para('https://github.com/serilog/serilog-aspnetcore','SmallGuide'),
        Spacer(1,15),para('Continue with the repository'),para('README.md gives the fastest start. docs/Runbook.md covers local setup and incident diagnosis. docs/API.md documents routes. SECURITY.md records controls and limitations. docs/GitHub-and-CV.md explains a private repository and truthful portfolio wording.')])
    doc=SimpleDocTemplate(str(out/'Study-Guide.pdf'),pagesize=letter,rightMargin=48,leftMargin=48,topMargin=45,bottomMargin=48,title='HypermarketHub Backend Engineering Study Guide',author='HypermarketHub')
    doc.build(story,onFirstPage=footer,onLaterPages=footer)
    renderSVG.drawToFile(erd(),str(out/'ERD.svg'))
    renderSVG.drawToFile(topology(),str(out/'Architecture.svg'))
    markdown='# HypermarketHub Backend Engineering Study Guide\n\n'
    for i,(title,source,body) in enumerate(chapters,1):markdown+=f'## {i:02d} {title}\n\nRead the code: `{source}`\n\n{body}\n\n'
    (out/'Study-Guide.md').write_text(markdown,encoding='utf-8')
    print('Generated PDF, Markdown guide and SVG diagrams')

if __name__=='__main__':build()
