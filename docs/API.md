# API reference

All public business routes use JSON and a `/api/v1` prefix. Send `Authorization: Bearer <accessToken>` except for register/login/refresh/logout. Date/time values use UTC offsets. Prices are decimal EGP amounts; quantities are whole packaged units.

## Identity at port 5101

| Method and route | Access | Input / behavior |
|---|---|---|
| POST /api/v1/auth/register | Public | email, password, displayName; always Customer; 201 |
| POST /api/v1/auth/login | Public | email, password; returns accessToken, refreshToken, expiresIn and tokenType |
| POST /api/v1/auth/refresh | Public bearer of refresh secret | refreshToken; rotates once and returns a new pair |
| POST /api/v1/auth/logout | Public bearer of refresh secret | refreshToken; revokes that session family; 204 |
| GET /api/v1/auth/me | Any account | Current active profile |
| GET /api/v1/users/?page=1 | Owner | Fifty profiles per page, never password hashes |
| POST /api/v1/users/staff | Owner | email, password, displayName; creates Staff; 201 |
| PATCH /api/v1/users/{id}/status | Owner | active boolean; Owner accounts cannot be disabled; 204 |

Registration conflicts return a generic 409. Login failures use a generic 401. Tokens are not cookies; the API does not store a browser session. Access tokens last ten minutes. Refresh tokens expire seven days after their issuance; rotation extends that lifetime. This implementation does not enforce an absolute family lifetime.

## Inventory at port 5102

| Method and route | Access | Input / behavior |
|---|---|---|
| GET /api/v1/products/?search=Milk&page=1&size=20 | Any account | Page size 1-100; name contains search or exact barcode |
| GET /api/v1/products/{id} | Any account | Product with base64 version |
| POST /api/v1/products/ | Staff/Owner | barcode, name, category, price; stock starts at zero; 201 |
| PUT /api/v1/products/{id} | Staff/Owner | name, category, price, active, version; 200 |
| POST /api/v1/products/{id}/stock | Staff/Owner | delta, reason, version; positive receipt or negative correction; 200 |
| GET /api/v1/products/{id}/movements?page=1 | Staff/Owner | Fifty movements per page |

Inactive products remain visible in this management API but cannot be purchased. Barcode is immutable after creation. Category is a validated label rather than a separate entity. Delete is intentionally replaced with deactivation to retain order and stock history. On a version conflict, reload and reconsider the edit rather than blindly replaying a stale write.

## Sales at port 5103

| Method and route | Access | Input / behavior |
|---|---|---|
| POST /api/v1/orders/ | Any account | items and maximumTotal; Idempotency-Key UUID required; 202 + Location |
| GET /api/v1/orders/?page=1 | Any account | Current user's orders only |
| GET /api/v1/orders/all?page=1 | Staff/Owner | All orders, fifty per page |
| GET /api/v1/orders/{id} | Owner of order or Staff/Owner | Current state and price snapshot |
| POST /api/v1/orders/{id}/cancel | Owner of order or Staff/Owner | Persist cancellation request; 202; poll for completion |
| POST /api/v1/orders/{id}/fulfill | Staff/Owner | Commit to fulfillment; 202; poll for Fulfilled |

Checkout example:

```http
POST /api/v1/orders/
Authorization: Bearer YOUR_ACCESS_TOKEN
Idempotency-Key: 30c677de-9ccb-45b1-82c6-8e62a3f4b7d5
Content-Type: application/json

{
  "items": [
    { "productId": "10000000-0000-0000-0000-000000000001", "quantity": 2 }
  ],
  "maximumTotal": 120.00
}
```

The order never accepts customerId, role, status or unit price from the caller. MaximumTotal is a spending ceiling, not a trusted product price. Pending orders can have zero totals and empty names until Inventory supplies the authoritative snapshot. Retry the same purchase with the same UUID and same body. A changed body with the same key returns 409. Different users may use the same UUID without sharing orders.

## Internal Inventory contract

These routes use `X-Service-Key`, not a user's JWT. They must be isolated from public ingress in a deployed environment. Sales sends its own configured credential.

| Route | Behavior |
|---|---|
| POST /internal/reservations/{orderId} | Body: items with productId/quantity; returns lines with productName/unitPrice/quantity; atomic and idempotent |
| DELETE /internal/reservations/{orderId} | Releases once; absent reservation creates a cancellation tombstone; 204 |
| PUT /internal/reservations/{orderId}/finalize | Marks sold stock non-cancellable; idempotent; 204 |

All three are represented in the Postman collection as missing-key negative tests. Successful effects are exercised through Sales scenarios and real SQL integration tests. For direct manual debugging, copy the request and add X-Service-Key from your ignored local configuration; never export that value into the committed collection.

## Common HTTP behavior

200 means successful read/update, 201 means a newly created resource, 202 means durable work was accepted, and 204 has no body. 400 indicates validation, 401 failed authentication, 403 insufficient role, 404 absence or inaccessible ownership, 409 a state/version/idempotency conflict, and 429 rate limiting. Unexpected errors return a generic 500 with a diagnostic trace ID. Transient SQL/HTTP failures in the worker remain retryable; no client error response is treated as proof that a network call had no side effect.

Every service has `/health/live`, `/health/ready` and development-only `/openapi/v1.json`. The Postman collection is the runnable request catalog; OpenAPI supplies generated schemas. There is no Swagger UI package in this release.
