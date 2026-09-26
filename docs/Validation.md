# Validation from JSON to SQL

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
