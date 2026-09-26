# SQL Server data dictionary

Generated from committed migrations by tools/build_erd.py. SchemaContractTests compares the snapshot to live SQL metadata.

## Identity

```mermaid
erDiagram
  Accounts ||--o{ RefreshSessions : "AccountId"
```

### Accounts

| Column | SQL type | Nullable | Key |
|---|---|---|---|
| Id | uniqueidentifier | False | PK |
| Email | nvarchar(254) | False |  |
| DisplayName | nvarchar(100) | False |  |
| PasswordHash | nvarchar(512) | False |  |
| Role | nvarchar(16) | False |  |
| Active | bit | False |  |
| FailedAttempts | int | False |  |
| LockedUntil | datetimeoffset | True |  |
| Version | rowversion | False |  |

Unique index: Email.

### SecurityEvents

| Column | SQL type | Nullable | Key |
|---|---|---|---|
| Id | uniqueidentifier | False | PK |
| AccountId | uniqueidentifier | False |  |
| Action | nvarchar(80) | False |  |
| CreatedAt | datetimeoffset | False |  |

### RefreshSessions

| Column | SQL type | Nullable | Key |
|---|---|---|---|
| Id | uniqueidentifier | False | PK |
| AccountId | uniqueidentifier | False | FK |
| FamilyId | uniqueidentifier | False |  |
| TokenHash | nvarchar(64) | False |  |
| ExpiresAt | datetimeoffset | False |  |
| RevokedAt | datetimeoffset | True |  |

Unique index: TokenHash.

## Inventory

```mermaid
erDiagram
  Products ||--o{ StockMovements : "ProductId"
  Products ||--o{ ReservationLine : "ProductId"
  Reservations ||--o{ ReservationLine : "ReservationId"
```

### Products

| Column | SQL type | Nullable | Key |
|---|---|---|---|
| Id | uniqueidentifier | False | PK |
| Barcode | nvarchar(32) | False |  |
| Name | nvarchar(120) | False |  |
| Category | nvarchar(80) | False |  |
| Price | decimal(18,2) | False |  |
| Stock | int | False |  |
| Active | bit | False |  |
| Version | rowversion | False |  |

Unique index: Barcode.

### Reservations

| Column | SQL type | Nullable | Key |
|---|---|---|---|
| Id | uniqueidentifier | False | PK |
| RequestHash | nvarchar(64) | False |  |
| Released | bit | False |  |
| Finalized | bit | False |  |

### StockMovements

| Column | SQL type | Nullable | Key |
|---|---|---|---|
| Id | uniqueidentifier | False | PK |
| ProductId | uniqueidentifier | False | FK |
| Delta | int | False |  |
| Reason | nvarchar(240) | False |  |
| ActorId | uniqueidentifier | False |  |
| CreatedAt | datetimeoffset | False |  |

### ReservationLine

| Column | SQL type | Nullable | Key |
|---|---|---|---|
| Id | uniqueidentifier | False | PK |
| ReservationId | uniqueidentifier | False | FK |
| ProductId | uniqueidentifier | False | FK |
| ProductName | nvarchar(120) | False |  |
| UnitPrice | decimal(18,2) | False |  |
| Quantity | int | False |  |

## Sales

```mermaid
erDiagram
  Orders ||--o{ OrderEvent : "OrderId"
  Orders ||--o{ OrderLine : "OrderId"
```

### Orders

| Column | SQL type | Nullable | Key |
|---|---|---|---|
| Id | uniqueidentifier | False | PK |
| CustomerId | uniqueidentifier | False |  |
| IdempotencyKey | uniqueidentifier | False |  |
| RequestHash | nvarchar(64) | False |  |
| MaximumTotal | decimal(18,2) | False |  |
| Total | decimal(18,2) | False |  |
| Currency | nvarchar(3) | False |  |
| Status | nvarchar(24) | False |  |
| FailureReason | nvarchar(240) | True |  |
| CreatedAt | datetimeoffset | False |  |
| NextAttemptAt | datetimeoffset | False |  |
| Attempts | int | False |  |
| Version | rowversion | False |  |

Unique index: CustomerId, IdempotencyKey.

### OrderEvent

| Column | SQL type | Nullable | Key |
|---|---|---|---|
| Id | uniqueidentifier | False | PK |
| OrderId | uniqueidentifier | False | FK |
| Action | nvarchar(80) | False |  |
| CreatedAt | datetimeoffset | False |  |

### OrderLine

| Column | SQL type | Nullable | Key |
|---|---|---|---|
| Id | uniqueidentifier | False | PK |
| OrderId | uniqueidentifier | False | FK |
| ProductId | uniqueidentifier | False |  |
| ProductName | nvarchar(120) | False |  |
| UnitPrice | decimal(18,2) | False |  |
| Quantity | int | False |  |

Unique index: OrderId, ProductId.

## Logical references and deployment ledger

Accounts to Orders.CustomerId, Accounts to StockMovements.ActorId, Products to OrderLine.ProductId, and Orders.Id to Reservations.Id have no cross-database foreign keys. SecurityEvents.AccountId also intentionally has no local FK. Guid.Empty ActorId marks automated stock effects.

SchemaVersions is created by the deployment tool in each database: Name nvarchar(160) primary key, Hash char(64), AppliedAt datetimeoffset. It is not part of the service EF model.
