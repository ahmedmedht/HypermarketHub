# Verification record

Revised and verified locally on Windows on 26 September 2026 using SDK 10.0.401, runtime 10.0.12 and real SQL Server 2022. These are measured checks, not a production readiness certification.

| Check | Result |
|---|---|
| Locked restore and Release build | Passed; zero build warnings/errors |
| Domain/property project | 19 passed; three properties each run 300 generated cases |
| Unit/component/validation/architecture project | 142 passed |
| SQL/schema/HTTP/security/contract project | 62 passed |
| Total automated .NET tests | **223 passed, zero failed, zero skipped** |
| Contract-only runner without SQL configuration | 8 passed (subset of the 223) |
| Coverage collection | Cobertura XML for three projects; union: 833/859 source lines (97.0%) |
| Postman/Newman against three running APIs | **69 requests, 81 assertions, zero failures** |
| Live/readiness smoke checks | Six endpoints passed |
| Stryker 5.0.0, Account.cs scope | 66.67%; 20 killed, 8 survived, 2 no-coverage, 4 ignored; baseline threshold 60 passed |
| BenchmarkDotNet 0.15.8 | Two ShortRun benchmarks completed with memory diagnostics |
| Bounded API load probe | 50 requests, concurrency 2, all HTTP 200; p50 2.52 ms, p95 9.05 ms in this local warm-process sample |
| Live NuGet known vulnerability scan | No vulnerable direct/transitive package entries reported |
| SQL migrations/sample data/bootstrap | Native setup executed; migration replay previously verified |
| Docker Compose configuration | docker compose config --quiet passed |
| PowerShell helpers | All parsed successfully; local start/stop/seed/test runners executed |

The load sample lasted approximately 0.085 seconds on a development machine and is deliberately tiny. It is not a sustained capacity estimate, stress/soak test or SLA. The microbenchmarks isolate tiny domain operations and do not measure HTTP or SQL throughput. Raw benchmark output is in ignored BenchmarkDotNet.Artifacts; the local load report is in .local/load-probe.json.

Stryker's score applies only to Account.cs, including the simple record classes currently in that file. Surviving mutants concerned strings/default values, while two strings had no unit coverage. See Testing.md for interpretation; no exclusions were added merely to inflate the score. A fresh run through Run-Tests -Suite Mutation reproduced the same result after formatting.

The expanded suite found and fixed RSA provider-cache lifetime failures and lost/mismatched error trace headers. The concurrent stock test also exposed EF wrapping SQL deadlock 1205 in an execution-strategy exception. The harness now recognizes only that specific underlying SQL error as an expected losing attempt; unrelated exceptions still fail. Serializable transactions are not described as deadlock-free.

## Evidence locations

The latest complete passing coverage run is under TestResults/Coverage/<project>/ with TRX timestamps identifying the latest complete passing run. Earlier failed development runs are retained; select the latest complete run when reviewing evidence. Stryker reports are under tests/HypermarketHub.DomainTests/StrykerOutput/2026-09-26.13-28-14/reports/. Raw Newman output is .local/newman-e2e.json and can contain credentials/tokens; it must never be committed or shared. The portable archive excludes all these private/build outputs.

All three English PDFs were rendered to page images for visual review. Study-Guide includes revised validation, testing, company/cloud database and Docker material. Interview-Questions contains 80 questions in 20 topic groups plus a practice plan. ERD contains four pages generated from SQL. The expanded suite also validates all three schemas against real metadata and runs the actual background worker through an injected HTTP failure. See Test-Coverage-Map.md and Coverage-Summary.md for scope and measured source coverage.

## Not executed or not complete

Docker Desktop's engine reports HCS_E_HYPERV_NOT_INSTALLED, hasNoVirtualization=true and a failed WSL2 distribution import. Docker's API consequently returns HTTP 500. Container images/stack were **not** built or run successfully on this host; see Docker-Guide.md for host prerequisite repair. The Docker demo-profile helper is supplied but has not been verified against a live container stack.

GitHub Actions has not run remotely because no repository was created/pushed. No cloud deployment, independent penetration test, prolonged load/soak assessment, production migration rehearsal or backup-restore drill was performed. Company/cloud database instructions describe the required workflow; no real company server was accessed.
