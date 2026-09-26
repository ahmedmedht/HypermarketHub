# Architecture and entity relationships

## Service topology

```mermaid
flowchart LR
  Client[Postman or future frontend] --> Identity[Identity API]
  Client --> Inventory[Inventory API]
  Client --> Sales[Sales API]
  Identity --> IdentityDB[(Identity database)]
  Inventory --> InventoryDB[(Inventory database)]
  Sales --> SalesDB[(Sales database)]
  Sales --> Worker[Durable order coordinator]
  Worker -->|Authenticated HTTP| Inventory
```

All databases can share one SQL Server instance locally. Ownership remains separate: no cross-database queries, shared DbContext or cross-service foreign keys. Docker runtime logins have read/write access to their own database only. The local Windows setup uses the developer's Windows identity for convenience.

## Clean Architecture dependencies

```mermaid
flowchart TD
  API --> Application
  API --> Infrastructure
  Infrastructure --> Application
  Application --> Domain
  Domain --> Core[BuildingBlocks.Core]
```

The API is the composition root. It knows Infrastructure only to wire adapters into dependency injection. Application code does not depend on EF Core or another service's assemblies. Sales communicates with Inventory through an HTTP contract and maps the response into its own PricedItem record.

## Physical ERD

The [four-page ERD PDF](ERD.pdf) contains a service overview and one detailed diagram per database. The [data dictionary](Data-Dictionary.md) lists every business column, exact SQL type, nullability, primary/foreign key and unique index, with Mermaid diagrams. Scalable versions: [Identity](ERD-Identity.svg), [Inventory](ERD-Inventory.svg), [Sales](ERD-Sales.svg), and [overview](ERD.svg).

Run `python tools/build_erd.py` after adding a migration. The generator reads the committed SQL scripts and writes these artifacts plus `schema.json`. SchemaContractTests compare that specification with real SQL Server metadata, so a stale diagram fails verification. The parser supports this repository's SQL subset; extend it and its validation when introducing a new DDL shape.

Solid relationships are actual SQL foreign keys inside a service. Dashed references in the overview represent IDs owned by another service and have no cross-database foreign key. SecurityEvents.AccountId is deliberately not constrained, preserving audit history if a future retention policy removes accounts. An automated stock reservation records Guid.Empty as ActorId. SQL permits zero child rows; application factories impose stronger rules, including at least one order line.

Each deployed database additionally has a SchemaVersions migration ledger created by the deployment tool. It is documented separately from the business tables. SQL scripts are authoritative; exact names and lengths in the generated dictionary include RefreshSessions.TokenHash as nvarchar(64) and Orders.Currency as nvarchar(3).

## Order state machine

```mermaid
stateDiagram-v2
  [*] --> Pending: accept checkout
  Pending --> Confirmed: inventory reserved within budget
  Pending --> Rejected: unavailable product
  Pending --> CancellationPending: customer cancels
  Pending --> CancellationPending: price exceeds maximum
  Confirmed --> CancellationPending: customer or staff cancels
  Confirmed --> FulfillmentPending: staff commits to fulfillment
  CancellationPending --> Cancelled: inventory released
  CancellationPending --> Rejected: over-budget inventory released
  FulfillmentPending --> Fulfilled: inventory reservation finalized
```

No payment is captured. Fulfillment means a staff member has committed the order to handover; this sample has no card, VAT, electronic invoice or cash reconciliation subsystem. Cancellation is blocked once fulfillment has begun. Returns require a separate workflow rather than silently restoring sold stock.

## Recovery guarantees and limits

The coordinator polls every two seconds and processes up to fifty due IDs per cycle, sequentially. Failures receive exponential backoff capped at sixty seconds. A fresh DI scope and DbContext are used per operation. Multiple workers may select the same row; Inventory idempotency and Sales rowversion protect correctness, though this creates duplicate work. The initial deployment should use one Sales replica.

If Inventory commits a reservation and Sales crashes, the next attempt reuses the same order ID, reads the existing reservation and saves the original prices. If cancellation reaches Inventory first, an empty released reservation acts as a tombstone and blocks a late reservation. Finalization fences off later release. Orders remain pending during an outage rather than being falsely marked successful. Permanent configuration failures require an operator; alert on old pending records and growing attempts.

This is a persisted saga with at-least-once calls and idempotent effects. It does not claim exactly-once network delivery. There is no distributed transaction and no RabbitMQ deployment.
