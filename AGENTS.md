# AGENTS.md

Instructions for AI coding agents (Claude Code, Copilot, Cursor, Codex, etc.) working in this repo. Humans: see [README.md](README.md).

## Project
A card **payment gateway** API for the Checkout.com take-home assessment. Merchants submit card payments, which are validated and forwarded to a simulated acquiring bank, and can retrieve past payments.

- Brief: [docs/assessment.md](docs/assessment.md). Design: [docs/design.md](docs/design.md). Plan and progress: [docs/implementation-plan.md](docs/implementation-plan.md).
- **The design doc is the source of truth.** If a change deviates from it, update its decisions table (§12) in the same PR.

## Commands
```bash
docker compose up -d bank_simulator      # bank simulator on :8080 (needed for e2e tests and running locally)
dotnet restore --locked-mode
dotnet build                             # warnings are errors (Directory.Build.props)
dotnet test                              # all tests; e2e tests need the simulator running
./tools/coverage.sh                      # unit + integration; fails below 100% line or branch coverage
dotnet format --verify-no-changes        # CI fails if this reports changes
./tools/lint.sh                          # shell scripts, Dockerfile and GitHub workflows; needs Docker
dotnet run --project src/PaymentGateway.Api
docker compose --profile observability up -d --build   # optional: API on :5067 + Grafana on :3000
./tools/security.sh                      # vulnerable packages and secrets; needs Docker and jq
./tools/zap/scan.sh                      # ZAP scan; needs curl, jq, and the API and simulator running in compose
docker compose run --rm k6               # k6 smoke test against that API; SCENARIO=load or alert-demo for the others
```

## Stack and conventions
- .NET 10 (LTS), C# latest, nullable enabled, **warnings are errors**.
- **Minimal APIs** with `TypedResults` and route groups. No controllers. Handlers are named methods, not inline lambdas (design §9.1).
- JSON is **snake_case**. Enums are serialised as strings.
- Errors are RFC 9457 ProblemDetails. Validation failures are **422** with `error_type: "request_invalid"`, `error_codes` and `payment_status: "Rejected"`.
- Code is organised **by feature** (`Payments/`, `AcquiringBank/`, `Idempotency/`, `Observability/`) in one API project. Don't add projects or layers.
- Inject `TimeProvider` for anything time-based (expiry, TTLs). Never call `DateTime.Now` or `DateTime.UtcNow` directly.
- **Expected outcomes are values, not exceptions** (validation result, `BankAuthorizationResult`). Exceptions are for bugs.
- Logging uses `[LoggerMessage]` source-generated methods in `Observability/LogMessages.cs`.
- Metrics and spans go through `PaymentsTelemetry` (`IMeterFactory` / `ActivitySource`).
- Respect `.editorconfig` (CRLF line endings for `.cs`). Extra style rules that fail the build are in `.globalconfig`.
- **Writing style (docs, comments, commit messages, PR descriptions):** no emojis, and use a plain hyphen `-` instead of em dashes (`—`) or en dashes (`–`), including in ranges (`14-19`).

## Hard rules (never break these)
1. **Never log, store, trace or return a full card number (PAN) or CVV.** Use the `CardNumber` type, whose `ToString()` is masked. `Reveal()` is only called when building the bank request. Responses carry the last four digits only.
2. **No automatic retries on the bank `POST`.** It isn't idempotent and could double-charge. Timeouts and the circuit breaker are fine.
3. **Rejected (invalid) requests never call the bank** and are never stored.
4. **The idempotency lookup happens before validation.** A replay returns the original result unchanged.
5. **Don't modify** `imposters/` or `.editorconfig` (assessment rules).
6. **Don't push or open PRs against `cko-recruitment`.** The `upstream` remote is read-only. Work on `origin` (our private repo) through PRs.
7. Don't add MediatR, AutoMapper, FluentAssertions (v8+) or Moq. Any new package needs a one-line justification in the PR.
8. Keep it simple. The brief explicitly discourages over-engineering, so build only what `docs/design.md` describes.

## Testing
- Every behaviour change comes with tests. Unit tests use hand-written fakes and `FakeTimeProvider`.
- Integration tests use `WebApplicationFactory<Program>` with a fake `IAcquiringBank`. End-to-end tests run against the real simulator.
- The test asserting that the PAN and CVV never appear in logs must always pass. Never weaken or skip it.
- Use table-driven tests (`[Theory]`) for validation boundaries. Cover the edge cases in design §9.2.
- **Line and branch coverage stay at 100%.** Don't use `[ExcludeFromCodeCoverage]`. Simplify or remove code that can't be tested, and never write a test without meaningful assertions just to reach the number.

## Definition of done
`dotnet format --verify-no-changes`, `./tools/lint.sh`, `dotnet build`, `dotnet test` and `./tools/coverage.sh` all pass, CI is green, and the docs are updated if behaviour or decisions changed. If AI was involved, note it in `docs/ai-usage.md`.
