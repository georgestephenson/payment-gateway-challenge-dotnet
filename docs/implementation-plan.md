# Payment Gateway - Implementation Plan

This is the build order for [design.md](design.md). Each phase ends with a green build, passing tests and a small, focused commit (or a PR within our own repository, so CI history is visible to reviewers).

**Priorities:** phases are tagged **Must / Should**. All phases are built. The Must phases come first, so the core is complete and polished before the operational extras.

---

## Phase overview

| # | Phase | Priority |
|---|---|---|
| 1 | Foundations & template fixes | Must |
| 2 | CI skeleton | Must |
| 3 | Domain + validation (TDD) | Must |
| 4 | Acquiring bank client | Must |
| 5 | Endpoints, processing, persistence, errors | Must |
| 6 | Idempotency | Must |
| 7 | Observability in code | Must |
| 8 | README + design notes + AI usage | Must |
| 9 | Observability stack: dashboard, alerts, runbooks, k6 | Should |
| 10 | CI completion: e2e, k6 smoke, security, ZAP scan, container | Should |

Deliberately **not** built (beyond the brief and not a recruiter priority): merchant authentication, a redaction library, a `Money` type. Each is listed in the README's "Taking it further" or the design's decisions table.

---

## Phase 1 - Foundations & template fixes (Must)

- [x] Add `global.json` pinning the .NET 10 SDK (`10.0.1xx`, `rollForward: latestFeature`).
- [x] Retarget the projects to `net10.0`. Migrate `PaymentGateway.sln` → `PaymentGateway.slnx` (`dotnet sln migrate`).
- [x] `Directory.Build.props`: `Nullable=enable`, `ImplicitUsings`, `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild`. NuGet audit warnings stay warnings (design §10).
- [x] `Directory.Packages.props` (central package management) + `RestorePackagesWithLockFile`.
- [x] Replace Swashbuckle with `Microsoft.AspNetCore.OpenApi` + `Scalar.AspNetCore` (dev only).
- [x] Replace the template's test project with `IntegrationTests`. `UnitTests` arrives in Phase 3 and `EndToEndTests` in Phase 5, when there's something to test (an empty test project fails the run). Upgrade to xUnit v3 + `Microsoft.AspNetCore.Mvc.Testing` 10.x (the template had a mismatched 6.0.24).
- [x] Run tests on Microsoft.Testing.Platform (`"test": { "runner": "Microsoft.Testing.Platform" }` in `global.json`). xUnit v3 4.x no longer runs through the old VSTest path on the .NET 10 SDK.
- [x] `tools/coverage.sh`: the 100% line and branch gate from design §9.1, with ReportGenerator pinned in the local tool manifest.
- [x] Health checks `/health/live` and `/health/ready` (brought forward from Phase 5, so the app has something to test). HSTS and HTTPS redirection outside development.
- [x] `.gitattributes`, so `.cs` files get the CRLF endings `.editorconfig` requires on every platform.
- [x] Remove the template's code that gets replaced: `PostPaymentRequest` (int last four / int CVV), duplicate `Get`/`PostPaymentResponse` models, the `List<T>` repository, the namespace/folder mismatch on `PaymentStatus`, and the GET endpoint that returned `200 null` instead of 404.
- [x] Respect `.editorconfig` (CRLF for `.cs`, don't modify the file) and leave `imposters/` untouched.

**Done when:** `dotnet build`, `dotnet test` and `./tools/coverage.sh` pass on a clean clone. **Every later phase also ends at 100% line and branch coverage.**

## Phase 2 - CI skeleton (Must)

Ships in the same PR as Phase 1 (see "Git workflow"), so every later phase is gated by CI.
- [x] `.github/workflows/ci.yml`: checkout → setup-dotnet (from `global.json`) → `dotnet restore --locked-mode` → `dotnet format --verify-no-changes` → `dotnet build -c Release --no-restore` → `./tools/coverage.sh` (unit + integration, fails below 100%) with results and coverage written to the job summary.
- [x] Pin actions to SHAs. Set `permissions: contents: read`. Add a concurrency group to cancel superseded runs.

**Done when:** a PR in our own private repo shows a green check.

### Linting (added after Phase 4)
- [x] `.globalconfig`: style rules that fail the build (unused usings, unused private members, file-scoped namespaces).
- [x] `tools/lint.sh` and a `lint` CI job: ShellCheck, actionlint and zizmor, with images pinned by digest.
- [ ] Add hadolint when the `Dockerfile` arrives in Phase 9.

### Exercising the pipeline on the private repo
- Work on short-lived branches and merge through PRs, so every phase leaves a CI run in the history. That history is evidence for reviewers.
- **Prove the gates fail when they should.** Open one deliberately broken PR (for example, log the raw card number) and show the PAN-never-logged test turning it red, then close it. That's a stronger demo than a list of green ticks.
- Private-repo constraints on a personal account (check the account's plan and billing page):
  - Actions minutes are metered (the Free plan includes 2,000/month). One CI run should use an estimated 10-15 billed minutes across all jobs, which leaves plenty of room.
  - **Code scanning (CodeQL) results and SARIF uploads need GitHub Code Security** on private repos, so we don't rely on the Security tab. Scanners write to the job summary and artifacts instead.
  - **Branch protection / required checks aren't enforced on private repos on the Free plan.** We still merge via PRs; enforcement is a README note.
  - Every plan-driven limitation is recorded **with its reason** in design §13 and the README's "Known limitations and why".
- Reviewers need to be invited as collaborators to see the code and the Actions runs.

## Phase 3 - Domain + validation (Must, test-first)

- [x] Create the `UnitTests` project.
- [x] `PaymentStatus` (Authorized, Declined, Rejected) serialised as strings.
- [x] `CardNumber` value object (masked `ToString`, `LastFour`, `Reveal()`), `ExpiryDate`, `SupportedCurrencies` allow-list.
- [x] `Payment` (immutable, no PAN/CVV).
- [x] `ProcessPaymentRequest` wire contract: snake_case, all fields nullable so "missing" can be told apart from "zero".
- [x] `ProcessPaymentValidator` with injected `TimeProvider`, returning **all** error codes (e.g. `card_number_invalid`), as in Checkout's `error_codes`.
- [x] Table-driven unit tests for every rule and boundary in design §3.1, including current month (valid), last month (expired) and December→January rollover, plus the card, CVV, expiry, amount and currency edge cases in design §9.2.

**Done when:** every validation rule has a passing positive and negative test.

## Phase 4 - Acquiring bank client (Must)

- [x] `IAcquiringBank.AuthorizeAsync(PaymentDetails)` → `BankAuthorizationResult`.
- [x] `BankSimulatorClient` (typed HttpClient), `BankSimulatorOptions` (validated on start, `appsettings` → `http://localhost:8080`).
- [x] Wire mapping (`expiry_date` = `MM/yyyy`). Response mapping per design §4.5.
- [x] `AddStandardResilienceHandler` with POST retries disabled, attempt/total timeouts and a circuit breaker.
- [x] Unit tests with a stub `HttpMessageHandler`: 200 auth, 200 decline, 503, 400, connection refused, timeout, plus the bank edge cases in design §9.2.
- [x] The bank call doesn't use the request's cancellation token, so a merchant disconnecting can't lose a payment.

## Phase 5 - Endpoints, processing, persistence, errors (Must)

- [x] `IPaymentRepository` + `InMemoryPaymentRepository` (`ConcurrentDictionary`).
- [x] `PaymentProcessor`: validate → bank → persist → result (idempotency is added in Phase 6).
- [x] `PaymentsEndpoints`: `MapGroup("/api/payments")`, POST/GET with `TypedResults`, `Location` header, ProblemDetails mapping (422/400/404/502/504).
- [x] `AddProblemDetails` + `IExceptionHandler`, `request_id` on all problem responses.
- [x] Strict JSON options, wrong-type-to-422 mapping and the 16 KB body cap (design §3.1).
- [x] Create the `EndToEndTests` project: authorised, declined and bank-unavailable payments against the real simulator.
- [x] Integration tests (WebApplicationFactory + fake bank) covering every row of the response tables in design §3, plus the JSON body and payment id edge cases in §9.2.

## Phase 6 - Idempotency (Must)

- [x] `IIdempotencyStore` with `TryBegin / Complete / Release`. In-memory implementation with an in-flight marker and 72h TTL (Checkout's window) via `TimeProvider`, with an expiry queue so memory stays bounded (design §4.6).
- [x] SHA-256 request fingerprint of the canonicalised body without the CVV (in memory only; the design notes the switch to HMAC if persisted).
- [x] Integrate into `PaymentProcessor`, with the lookup **before** validation.
- [x] Tests: replay returns an identical body plus `Idempotent-Replayed: true` and **the bank is called once**; different body → 422; concurrent duplicates (`Task.WhenAll`) → exactly one bank call, the others 409; 502 releases the key; TTL expiry; replay of an expired-card payment still succeeds; the idempotency edge cases in design §9.2.

## Phase 7 - Observability in code (Must)

- [ ] `PaymentsTelemetry`: `Meter` (via `IMeterFactory`) + `ActivitySource`, with instruments per design §8.2.
- [ ] `LogMessages.cs` with `[LoggerMessage]` definitions. One canonical payment-processed event.
- [ ] Make sure request/response bodies are never logged (no HTTP body logging, no body capture in OTel).
- [ ] OpenTelemetry: `AddOpenTelemetry().WithMetrics(...).WithTracing(...)` + logging. Exporting is enabled only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, so tests and plain `dotnet run` need nothing else.
- [ ] Register the resilience telemetry and the `Microsoft.AspNetCore.Hosting` / `System.Net.Http` meters.
- [ ] Tests: `MetricCollector<long>` asserts counters and tags per outcome. **`FakeLogCollector` asserts the PAN and CVV never appear in any log record.**

## Phase 8 - Documentation (Must)

### `README.md` (root): concise but complete, written for the assessors

It replaces the template README. Target: readable in **~10 minutes**, with every section linking to `docs/` for depth rather than repeating it. It must explain **every step of our process: design, planning and implementation**.

- [ ] **Summary:** what it does, in three lines, and how it maps to the brief's requirements (a requirement → endpoint/test table).
- [ ] **Quick start:** prerequisites (.NET 10 SDK or Docker only), `docker compose up`, `dotnet run`, `dotnet test`. Optional: `docker compose --profile observability up`.
- [ ] **API by example:** `curl` for authorised, declined, rejected, bank unavailable, retrieve, and idempotent replay, each with its response.
- [ ] **How we worked (the process):**
  1. *Research:* what we took from the brief and Checkout's public API conventions (idempotency window and caching, 422 error format), with links to Checkout's docs.
  2. *Design:* key decisions and why (short table, link to `docs/design.md`).
  3. *Planning:* phased plan with Must/Should priorities (link to `docs/implementation-plan.md`).
  4. *Implementation:* TDD per phase, PR per phase with CI gates, and the deliberately failing PR (links to PRs and Actions runs).
  5. *AI usage:* how AI was used, guarded and measured (link to `docs/ai-usage.md`, `AGENTS.md`, `.claude/skills/`).
- [ ] **Assumptions:** the short list from design §2.
- [ ] **Going beyond the brief:** idempotency, observability, CI. What each adds, and why it doesn't bloat the core.
- [ ] **Testing:** the pyramid, `./tools/coverage.sh`, the k6 and ZAP commands, and what each does and doesn't prove.
- [ ] **Observability:** dashboards, the 4 alerts and runbooks, and how to trigger an alert in 1 minute.
- [ ] **Known limitations and why:** includes the free-GitHub-plan constraints (design §13).
- [ ] **Three things we'd change next** (for the review conversation), then **"Taking it further"** (below).

### Agent files and AI notes
- [x] `AGENTS.md`: commands, conventions and hard rules for AI coding agents. `CLAUDE.md` imports it. *(Created during planning; update as phases land.)*
- [ ] `.claude/skills/pci-review/SKILL.md` and `.claude/skills/add-validation-rule/SKILL.md`: custom skills for the review and create steps (design §11).
- [ ] `docs/ai-usage.md`: how AI was used per phase, what was human-decided, how outputs were verified, and simple measurements (AI involvement per PR, issues caught by gates or review).

### Before submission
- [ ] **Explainability pass:** read every file and be able to explain each decision without notes. Simplify anything that can't be justified.
- [ ] **Rehearse live changes** for the review walkthrough: add a 4th currency, add a field to the response, stub a refund endpoint.

### "Taking it further" (README section outline)
- **Merchant authentication (first priority):** per-merchant API keys (or OAuth2 client credentials) mapping to a merchant id; scope `GET` and idempotency keys per merchant; 404 on cross-merchant reads to prevent IDOR.
- **Persistence:** Postgres with a unique `(merchant_id, idempotency_key)` constraint; Redis for the idempotency fast path; transactional outbox for events/webhooks.
- **Unknown outcomes:** a `Pending` status for bank timeouts, reconciliation via acquirer status query or bank-side idempotency, async completion + merchant webhooks.
- **Penetration test:** an independent specialist against a deployed environment, before launch, then at least yearly and after significant changes (PCI DSS requirement 11.4). Our ZAP scan doesn't replace it.
- **Security/PCI:** card vault + network tokens (the gateway never handles a raw PAN after ingress), HSM-backed keys, HMAC-keyed idempotency fingerprints once persisted, a redaction library as more teams log payment data, mTLS to the acquirer, rate limiting per merchant, PCI DSS v4.0 controls.
- **Payments features:** auth/capture split, refunds, voids, 3DS/SCA, more currencies with per-currency minor-unit rules, multi-acquirer routing and failover.
- **Observability:** multi-window burn-rate SLO alerts, per-acquirer/issuer/BIN acceptance dashboards, Datadog migration path (OTLP → Agent, monitors in Terraform), alert routing to PagerDuty/Slack with on-call rotation.
- **AI:** pre-auth risk scoring hook, anomaly detection on acceptance rate, AI-assisted incident triage over logs/traces.
- **Delivery:** CD to staging → canary gated on alerts → auto-rollback; contract tests (Pact) with the acquirer; mutation testing (Stryker); load, soak and stress tests (k6) in a production-like environment; chaos tests for bank latency.
- **API:** versioning (`/v1`), pagination/search for reconciliation, OpenAPI-generated SDKs.

---

## Phase 9 - Observability stack (Should)

- [ ] Multi-stage `Dockerfile` (SDK build → `aspnet:10.0-noble-chiseled`, non-root).
- [ ] `docker-compose.yml`: add an `api` service (from the Dockerfile) and `lgtm` (`grafana/otel-lgtm`, pinned tag) under `profiles: [observability]`. The `bank_simulator` service is unchanged.
- [ ] `observability/grafana/dashboards/payment-gateway.json` + provisioning YAML.
- [ ] `observability/grafana/alerting/rules.yaml` (the 4 alerts in design §8.5), `contact-points.yaml` (webhook/Slack placeholder), notification policy routing by severity.
- [ ] `docs/runbooks/<alert>.md`, one per alert: meaning, impact, first checks (dashboard panels, log queries), mitigations.
- [ ] `tools/k6/payments.js` with the `smoke`, `load` and `alert-demo` scenarios (design §9.3), run from the `grafana/k6` container with a pinned tag.
- [ ] Verify the `otel-lgtm` provisioning mount paths against the image's docs for the pinned version.

**Done when:** `docker compose --profile observability up` → run the k6 `alert-demo` scenario → `AcquiringBankUnavailable` fires within ~3 min → the dashboard exemplar opens the trace → the trace links to its logs.

## Phase 10 - CI completion (Should)

- [ ] `e2e` job: `docker compose up -d bank_simulator`, wait for port 8080, run `EndToEndTests`.
- [ ] `security` job: `dotnet package list --vulnerable --include-transitive` (fail on any) and the gitleaks CLI (secret scan of the history). Results go to the job summary. CodeQL is skipped while the repo is private (see Phase 2 notes) and can be switched on if the repo becomes public or gains Code Security.
- [ ] `performance` job: start the API and simulator, run the k6 `smoke` scenario, fail on a missed threshold. Summary goes to the job summary.
- [ ] `zap` job: start the API (Development, so the OpenAPI document is served) and simulator, run ZAP's API scan, fail on high or medium findings. Attach the report as an artifact. Accepted findings go in `tools/zap/rules.tsv` with a reason.
- [ ] Verify that the pinned ZAP version reads .NET 10's default OpenAPI 3.1 document. If not, generate 3.0 for the scan.
- [ ] `container` job: build the Phase 9 `Dockerfile`, Trivy scan (fail on HIGH/CRITICAL, table output to the job summary), push to GHCR (private package) on `main` only.
- [ ] `.github/dependabot.yml` (nuget, github-actions, docker; weekly, grouped).

---

## Review-day demo script (~10 min)

1. `docker compose --profile observability up -d` and show the clean startup.
2. `curl` authorised → declined → rejected (show the error codes) → `GET` (masked card).
3. Replay with the same `Idempotency-Key`: same id, `Idempotent-Replayed: true`, bank called once (show the trace). Different body → 422.
4. Run the k6 `alert-demo` scenario. Walk through the dashboard, then the firing alert, its runbook, an exemplar trace and the correlated logs.
5. Show the CI run on a PR (stages, coverage gate, k6 thresholds, ZAP report, Trivy and gitleaks output), then the deliberately broken PR that the gates turned red.
6. Show the PAN-never-logged test and `AGENTS.md`, and talk through how AI was used and kept in check.
7. Close with "Taking it further": unknown outcomes and reconciliation, which is the main gap a real gateway has to solve next.

## Working agreements

### Git workflow
- **Planning docs go straight to `main`.** There's no code or CI yet, so a PR adds nothing.
- **From Phase 1 on, open one PR per phase** on a short-lived branch (`phase-1-foundations`, `phase-3-validation`, …). CI runs on every PR, and the PR description records the phase's decisions for the README to link to.
- **Phases 1 and 2 ship as one PR.** The template's own not-found test fails today, so CI-first would start red. Bundling them means the first PR proves the .NET 10 upgrade under CI.
- **Every PR waits for a human review** before merging, even with green CI.
- **Merge with "Rebase and merge".** It keeps `main` linear and preserves the small commits (e.g. `test:` before `feat:`), so `git log` shows the workflow even if the submission is shared as a zip without PR pages.
- Delete branches after merging. Only push to `origin`; `upstream` is read-only.

### Commits
- Small, conventional commits (`feat:`, `test:`, `ci:`, `docs:`, `refactor:`), each making sense on its own.
- AI involvement is disclosed in `docs/ai-usage.md`, not in commit trailers.
- Every behaviour change comes with a test, and CI must be green before moving to the next phase.
- Any deviation from `design.md` gets a line added to its decisions table.
