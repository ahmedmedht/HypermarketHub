# Measured source line coverage

Latest complete local collection: **833/859 instrumented source lines (97.0%)**. Hits are unioned by source file and line across all three test projects; overlapping assemblies are not counted twice. Async state-machine lines are included. This is line coverage, not branch coverage or proof that every behavior is correct. API startup paths and failure handling can remain uncovered.

| Source file | Covered / instrumented | Line coverage |
|---|---:|---:|
| src/BuildingBlocks.Core/Rules.cs | 8 / 8 | 100.0% |
| src/BuildingBlocks.Validation/InputValidation.cs | 9 / 9 | 100.0% |
| src/BuildingBlocks.Web/JwtValidationKey.cs | 9 / 11 | 81.8% |
| src/BuildingBlocks.Web/WebDefaults.cs | 116 / 118 | 98.3% |
| src/Identity.Api/Program.cs | 23 / 32 | 71.9% |
| src/Identity.Application/AuthContracts.cs | 12 / 12 | 100.0% |
| src/Identity.Application/Validators.cs | 11 / 11 | 100.0% |
| src/Identity.Domain/Account.cs | 36 / 36 | 100.0% |
| src/Identity.Infrastructure/AuthService.cs | 80 / 80 | 100.0% |
| src/Identity.Infrastructure/IdentityDb.cs | 25 / 25 | 100.0% |
| src/Identity.Infrastructure/TokenIssuer.cs | 13 / 15 | 86.7% |
| src/Inventory.Api/Program.cs | 32 / 33 | 97.0% |
| src/Inventory.Application/InventoryService.cs | 86 / 86 | 100.0% |
| src/Inventory.Application/Validators.cs | 31 / 31 | 100.0% |
| src/Inventory.Domain/Product.cs | 43 / 43 | 100.0% |
| src/Inventory.Infrastructure/InventoryDb.cs | 19 / 19 | 100.0% |
| src/Inventory.Infrastructure/InventoryStore.cs | 23 / 24 | 95.8% |
| src/Sales.Api/Program.cs | 34 / 34 | 100.0% |
| src/Sales.Api/RecoveryWorker.cs | 19 / 23 | 82.6% |
| src/Sales.Application/OrderService.cs | 46 / 46 | 100.0% |
| src/Sales.Application/Validators.cs | 11 / 11 | 100.0% |
| src/Sales.Domain/Order.cs | 85 / 87 | 97.7% |
| src/Sales.Domain/RetrySchedule.cs | 3 / 3 | 100.0% |
| src/Sales.Infrastructure/InventoryClient.cs | 17 / 17 | 100.0% |
| src/Sales.Infrastructure/OrderStore.cs | 22 / 25 | 88.0% |
| src/Sales.Infrastructure/SalesDb.cs | 20 / 20 | 100.0% |

Regenerate after the full Coverage suite with `python tools/summarize_coverage.py`. Do not reuse old reports after source edits. The local reports used were:

- `TestResults/Coverage/HypermarketHub.DomainTests/4290a185-787a-4bc2-8bbf-eea320f6e3aa/coverage.cobertura.xml`
- `TestResults/Coverage/HypermarketHub.Tests/88f15fa6-0ca5-45c3-858c-1d5edca630bc/coverage.cobertura.xml`
- `TestResults/Coverage/HypermarketHub.SqlTests/2dcae0f0-2a86-4d1d-bbed-efc854fb887e/coverage.cobertura.xml`
