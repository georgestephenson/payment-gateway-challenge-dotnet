# Payment Gateway

An API that lets merchants take card payments. It validates each payment, sends it to the acquiring bank, and stores the result so the merchant can look it up later. Built with .NET 10 for the Checkout.com take-home assessment.

| The brief asks for | Where | Proved by |
|---|---|---|
| Process a payment: Authorized, Declined or Rejected | `POST /api/payments` | [PaymentsApiTests](test/PaymentGateway.Api.IntegrationTests/Payments/PaymentsApiTests.cs), [BankSimulatorTests](test/PaymentGateway.Api.EndToEndTests/BankSimulatorTests.cs) |
| Rejected payments never reach the bank | [PaymentProcessor](src/PaymentGateway.Api/Payments/PaymentProcessor.cs) | [PaymentProcessorTests](test/PaymentGateway.Api.UnitTests/Payments/PaymentProcessorTests.cs) |
| Every validation rule | [ProcessPaymentValidator](src/PaymentGateway.Api/Payments/ProcessPaymentValidator.cs) | [ProcessPaymentValidatorTests](test/PaymentGateway.Api.UnitTests/Payments/ProcessPaymentValidatorTests.cs) |
| Retrieve a payment, showing only the last four card digits | `GET /api/payments/{id}` | [PaymentsApiTests](test/PaymentGateway.Api.IntegrationTests/Payments/PaymentsApiTests.cs) |

To read the code, start with [PaymentProcessor](src/PaymentGateway.Api/Payments/PaymentProcessor.cs). It's the whole payment flow in one file.

## Quick start

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Docker.

```bash
docker compose up -d bank_simulator
dotnet run --project src/PaymentGateway.Api
```

Then open http://localhost:5067/scalar/ to try the API in a browser.

Outside development, HTTP is redirected to HTTPS. Behind a proxy that handles HTTPS, set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, or every request redirects forever. See [design §7](docs/design.md#7-security-and-compliance).

To run every test, with the simulator still running:

```bash
dotnet test
```

## The API by example

```bash
curl -i http://localhost:5067/api/payments \
  -H 'Content-Type: application/json' \
  -H 'Idempotency-Key: order-1234' \
  -d '{"card_number":"2222405343248877","expiry_month":4,"expiry_year":2030,"currency":"GBP","amount":1050,"cvv":"123"}'
```

```http
HTTP/1.1 201 Created
Location: /api/payments/01a28fbe-0ad0-7d25-a663-19ac66b731fb

{"id":"01a28fbe-0ad0-7d25-a663-19ac66b731fb","status":"Authorized","card_number_last_four":"8877","expiry_month":4,"expiry_year":2030,"currency":"GBP","amount":1050}
```

Change the request to see the other outcomes. The simulator decides by the last digit of the card number.

| Try | Response |
|---|---|
| Send the same request again | The same `201` and payment, plus `Idempotent-Replayed: true`. The bank isn't called again. |
| Same key, with a different amount | `422`, `idempotency_key_reused` |
| New key, with a card ending in an even digit | `201`, `"status":"Declined"` |
| New key, with a card ending in `0` | `502`, `bank_unavailable`. Nothing was charged. |
| New key, with currency `JPY` and no `cvv` | `422` Rejected, with every error code (below) |
| `curl http://localhost:5067/api/payments/{id}` | `200` with the payment, or `404` |

```json
{
  "type": "https://tools.ietf.org/html/rfc4918#section-11.2",
  "title": "Payment rejected",
  "status": 422,
  "error_type": "request_invalid",
  "error_codes": ["currency_not_supported", "cvv_required"],
  "payment_status": "Rejected",
  "request_id": "c7c3c766675183fb9ee37753465010d8"
}
```

All responses and error codes are in [design §3](docs/design.md#3-api-contract).

## Key decisions

Where the brief is silent, the API follows Checkout.com's public conventions. The full list, with the alternatives considered, is in [design §12](docs/design.md#12-key-decisions-adr-summary).

| Decision | Why |
|---|---|
| **A 502 always means nothing was charged. A 504 means we don't know.** | Merchants retry when told a payment failed. If the bank dropped the connection after we sent the request, the card may have been charged, so saying "failed" risks charging twice. |
| **Calls to the bank are never retried automatically.** | The bank has no way to recognise a repeat, so a retry could charge twice. |
| **A merchant disconnecting doesn't cancel the bank call.** | Otherwise a customer could be charged with no record of it. |
| **Invalid payments return 422 with a list of error codes.** | It matches Checkout.com, and separates "your payment is invalid" from "your JSON is broken" (400). |
| **Card numbers mask themselves.** | `CardNumber` prints as `************8877`. Getting the full number takes an explicit call, made only when building the bank request. |
| **One project, organised by feature.** | Two endpoints don't need layers of projects. Interfaces mark the parts that would be replaced, such as storage. |

### Assumptions

- Currencies are GBP, USD and EUR, in upper case.
- A card is valid until the end of its expiry month, in UTC.
- Amounts must be above zero.
- Rejected payments aren't stored and don't get an id.
- All requests come from one merchant, because the brief doesn't mention authentication.

The reasoning is in [design §2](docs/design.md#2-assumptions).

## Beyond the brief

- **Idempotency:** a merchant can safely retry with an `Idempotency-Key` header. Keys last 72 hours, as at Checkout.com. See [design §6](docs/design.md#6-idempotency).
- **Observability:** one structured log line per payment attempt, metrics and traces, all through OpenTelemetry. See [design §8](docs/design.md#8-observability).
- **CI:** every pull request is built, linted, tested and scanned before review. On `main`, the tested container image is also published to the repository's private registry.

The payment flow stays readable because these sit in their own folders.

## Observability

Optional, and needs only Docker. If you ran the API with `dotnet run`, stop it first, because this uses the same port.

```bash
docker compose --profile observability up -d --build
```

This starts the API and Grafana, with a [dashboard](http://localhost:3000/d/payment-gateway) and [five alerts](http://localhost:3000/alerting/list) already set up. No login is needed.

| Alert | What it tells you |
|---|---|
| AcquiringBankUnavailable | The bank is failing, so merchants can't take payments |
| GatewayHigh5xxRate | Too many payment requests end in a server error |
| GatewayNotReporting | The gateway is down, or its metrics have stopped arriving |
| AuthorizationRateDrop | Nothing is broken, but the bank is declining more than usual |
| PaymentLatencyHigh | Payments are slow |

Each alert links to a [runbook](docs/runbooks/README.md) with what to check and what to do.

**To see one fire**, send five minutes of traffic in which three payments in ten fail at the bank:

```bash
SCENARIO=alert-demo docker compose run --rm k6
```

AcquiringBankUnavailable fires after about two and a half minutes. To investigate it, click a dot on the dashboard's latency panel to open that request's trace, then "Related logs" to see what the gateway logged.

To stop everything: `docker compose --profile observability down`.

## Testing

| Layer | What it covers | Needs Docker |
|---|---|---|
| Unit | Every validation rule and boundary, each bank outcome, idempotency | No |
| Integration | The HTTP contract, and the bank client against a server that stalls, drops connections and redirects | No |
| End to end | The whole gateway against the real bank simulator | Yes |

```bash
./tools/coverage.sh   # unit and integration tests; fails below 100% line or branch coverage
./tools/lint.sh       # shell scripts, Dockerfile and workflows; needs Docker
```

Full coverage shows that every branch ran, not that every result was checked. So the important safeguards were also removed on purpose to confirm that a test fails. Two examples:

- [CardDataTests](test/PaymentGateway.Api.IntegrationTests/Observability/CardDataTests.cs) send every kind of request and check that no card number or CVV reaches the logs, traces or exported telemetry.
- [Pull request 8](https://github.com/georgestephenson/payment-gateway-challenge-dotnet/pull/8) logs a card number on purpose, and CI blocks it.

### Performance

With the [observability stack](#observability) running, [one k6 script](tools/k6/payments.js) sends the traffic:

```bash
docker compose run --rm k6                      # smoke test, 30 seconds
SCENARIO=load docker compose run --rm k6        # up to 100 payments a second, 3 minutes
```

Each payment is sent three times at once with the same idempotency key. The run fails if that ever creates more than one payment, if any response is unexpected, or if 1% of requests take over a second.

This catches slowdowns and concurrency bugs. It doesn't show what production could handle, because everything runs on one machine with a simulated bank.

### Security

```bash
./tools/security.sh   # vulnerable packages, and secrets in the git history; needs Docker and jq

docker compose up -d --build --no-deps bank_simulator api
./tools/zap/scan.sh   # attacks the running API with OWASP ZAP; needs Docker, curl and jq
```

ZAP tries known attacks, such as injection, against every payment endpoint, and the build fails on any finding of low risk or above. It is an automated scan, not a penetration test: it can't find mistakes in the business logic, as a skilled tester would.

CI also scans the container image with Trivy.

## How it was built

1. **Research.** The brief, plus Checkout.com's public documentation for [idempotency](https://www.checkout.com/docs/developer-resources/api/idempotency) and [error formats](https://www.checkout.com/docs/developer-resources/codes/error-codes).
2. **Design.** [docs/design.md](docs/design.md) was written before any code, and updated whenever a decision changed.
3. **Planning.** [docs/implementation-plan.md](docs/implementation-plan.md) splits the work into phases, with the core first.
4. **Implementation.** Each phase is a [pull request](https://github.com/georgestephenson/payment-gateway-challenge-dotnet/pulls?q=is%3Apr) that explains its decisions. From phase 3, the tests were committed before the code.
5. **AI.** Claude Code wrote the code and documentation, working to the rules in [AGENTS.md](AGENTS.md). I set the priorities, made the decisions and reviewed the work. [docs/ai-usage.md](docs/ai-usage.md) records who did what, and the mistakes the checks caught.

## Known limitations

| Limitation | Why |
|---|---|
| Payments and idempotency keys are lost on restart | The brief allows in-memory storage, and a database would add setup for you |
| No merchant authentication | It isn't in the brief, and it would change the API you're testing against |
| An unknown outcome (504), or an unexpected error after the bank call (500), can't be resolved, and a retry could charge twice | The simulator has no way to ask what happened to a payment |
| CI checks aren't enforced on `main` | GitHub doesn't enforce them for private repositories on the free plan |

The complete list, with what production would do instead, is in [design §13](docs/design.md#13-known-limitations-and-why).

## What I'd change next

1. **Resolve unknown outcomes.** Store the payment as `Pending` before calling the bank, then confirm what happened using a status check or a reference the bank recognises. This is the biggest gap between this and a real gateway.
2. **Authenticate merchants.** API keys per merchant, with payments and idempotency keys scoped to each one. Until then, anyone with a payment id can read that payment.
3. **Use real storage.** PostgreSQL, with a unique constraint on merchant and idempotency key, so several instances can run at once.

### Taking it further

- **Payments:** separate capture, refunds and voids; 3D Secure; more currencies; more than one acquiring bank, with failover.
- **Security:** a card vault with network tokens, so most of the gateway never sees a card number; mutual TLS to the bank; rate limits per merchant; an independent penetration test before launch.
- **Operations:** deployment in stages, with automatic rollback when an alert fires; alerts on how fast the error budget is being used; load tests in an environment like production.
- **API:** versioning, search for reconciliation, webhooks, and SDKs generated from the OpenAPI document.
- **AI:** fraud scoring before authorisation, and spotting unusual drops in the authorisation rate.
