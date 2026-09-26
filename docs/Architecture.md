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

Solid relationships below are foreign keys inside one database. Accounts.Id to Orders.CustomerId, Accounts.Id to StockMovements.ActorId, Order.Id to Reservation.Id, and Products.Id to OrderLines.ProductId are logical references across services, deliberately **not** SQL foreign keys.

```mermaid
erDiagram
  Accounts ||--o{ RefreshSessions : owns
  Products ||--o{ StockMovements : records
  Products ||--o{ ReservationLine : reserves
  Reservations ||--o{ ReservationLine : contains
  Orders ||--|{ OrderLine : contains
  Orders ||--o{ OrderEvent : records
  Accounts {
    uniqueidentifier Id PK
    nvarchar Email UK
    nvarchar DisplayName
    nvarchar PasswordHash
    nvarchar Role
    bit Active
    int FailedAttempts
    datetimeoffset LockedUntil
    rowversion Version
  }
  RefreshSessions {
    uniqueidentifier Id PK
    uniqueidentifier AccountId FK
    uniqueidentifier FamilyId
    char TokenHash UK
    datetimeoffset ExpiresAt
    datetimeoffset RevokedAt
  }
  SecurityEvents {
    uniqueidentifier Id PK
    uniqueidentifier AccountId
    nvarchar Action
    datetimeoffset CreatedAt
  }
  Products {
    uniqueidentifier Id PK
    nvarchar Barcode UK
    nvarchar Name
    nvarchar Category
    decimal Price
    int Stock
    bit Active
    rowversion Version
  }
  StockMovements {
    uniqueidentifier Id PK
    uniqueidentifier ProductId FK
    int Delta
    nvarchar Reason
    uniqueidentifier ActorId
    datetimeoffset CreatedAt
  }
  Reservations {
    uniqueidentifier Id PK
    char RequestHash
    bit Released
    bit Finalized
  }
  ReservationLine {
    uniqueidentifier Id PK
    uniqueidentifier ReservationId FK
    uniqueidentifier ProductId FK
    nvarchar ProductName
    decimal UnitPrice
    int Quantity
  }
  Orders {
    uniqueidentifier Id PK
    uniqueidentifier CustomerId
    uniqueidentifier IdempotencyKey
    char RequestHash
    decimal MaximumTotal
    decimal Total
    char Currency
    nvarchar Status
    nvarchar FailureReason
    datetimeoffset CreatedAt
    datetimeoffset NextAttemptAt
    int Attempts
    rowversion Version
  }
  OrderLine {
    uniqueidentifier Id PK
    uniqueidentifier OrderId FK
    uniqueidentifier ProductId
    nvarchar ProductName
    decimal UnitPrice
    int Quantity
  }
  OrderEvent {
    uniqueidentifier Id PK
    uniqueidentifier OrderId FK
    nvarchar Action
    datetimeoffset CreatedAt
  }
```

Table names reflect EF's generated migration names. Each database also contains SchemaVersions for the deployment ledger. SQL scripts are authoritative for exact SQL types, lengths and indexes; the ERD uses concise type labels. Email, barcode and refresh-token hashes are uniquely indexed. Sales has a compound unique index on CustomerId and IdempotencyKey. OrderLine has a unique OrderId/ProductId pair. SecurityEvents deliberately has no foreign key to preserve audit records if a future retention policy removes accounts.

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
