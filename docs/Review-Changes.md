# Changes after the external review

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
