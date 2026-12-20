# Payment Gateway - Design

Status: **Implemented** · Target: .NET 10 (LTS) · Last updated: 2026-12-20

This document describes what was built, the decisions behind it, and the assumptions made. The phased build order lives in [implementation-plan.md](implementation-plan.md). The original brief is in [assessment.md](assessment.md).

---

## 1. Goals and non-goals

### Goals (from the brief)
1. A merchant can **process a card payment** and receive `Authorized`, `Declined` or `Rejected`.
2. A merchant can **retrieve a previously made payment** by id, with only the last four card digits exposed.
3. Code compiles, is covered by automated tests, and is **simple and maintainable**.

### Additional goals (recruiter priorities)
4. **Idempotent** payment creation, so a merchant can safely retry.
5. **Observability**: structured logs, metrics and traces, with useful dashboards and **alerts that map to real failure modes**.
6. **Pipelines**: CI that builds, checks, tests (including against the real bank simulator) and packages the service.
7. **AI signals**: open, guard-railed use of AI in how the project is built (see §11).
8. A README that explains how to run it and **how to take it further**.

### Non-goals
- Real persistence. An in-memory store is allowed by the brief. Interfaces are shaped so Postgres or Redis can replace it.
- Real card vaulting or tokenisation, 3DS/SCA, refunds, captures or multi-acquirer routing. These are listed as future work.
- **Merchant authentication.** The brief doesn't ask for it, and adding it would change the API a reviewer tests against. Every call is treated as coming from a single merchant. Per-merchant API keys (scoping `GET` and idempotency keys) are the first item in the README's "Taking it further".
- Production deployment (CD). The pipeline stops at a scanned container image.

### Guiding principle
> The **core** (payments API) stays small and readable. **Operational extras** (observability stack, CI, alert rules) live in their own folders and compose profile. A reviewer can read the core without wading through infrastructure, and can switch the extras on with one command.

---

## 2. Assumptions

| # | Assumption | Rationale |
|---|------------|-----------|
| A1 | Accepted currencies are **GBP, USD, EUR** only. They must be upper-case ISO 4217. | The brief caps validation at 3 codes. Strict casing avoids ambiguity. |
| A2 | A card is valid **until the end of its expiry month**. So `expiry_month/expiry_year` ≥ the current UTC month is accepted. | This is how card schemes treat expiry. "Now" comes from an injected `TimeProvider` so tests are deterministic. |
| A3 | `expiry_year` is a 4-digit year. | Avoids two-digit-year ambiguity. |
| A4 | `amount` is a **positive** integer in minor units (> 0), stored as `int`. | The brief says "integer". Zero-amount card verification is out of scope. `int` covers ~£21m, which is fine for card payments. Use `long` if this changes. |
| A5 | Card number and CVV are **strings**. | Preserves leading zeros. Lengths are character counts. |
| A6 | **Rejected** requests create no payment, get no id, and are not stored. | Brief: "No payment could be created". |
| A7 | If the bank **didn't process** the request (503, failed to connect in time, open circuit), the gateway returns **502**. Nothing was charged, no payment is stored, and the merchant may retry with the same idempotency key. | Stored payments may only be `Authorized` or `Declined` per the brief. |
| A8 | If a request was sent but **no usable answer came back** (timeout, dropped connection, redirect, 5xx other than 503, unreadable success response), the outcome is **unknown**. The gateway returns **504** and logs/alerts it. Reconciliation is future work. | The bank simulator has no idempotency or status query, so we can't safely retry or reconcile. |
| A9 | The bank's `authorization_code` is stored internally but not returned to merchants. | It's not in the required response fields. It's kept for support and reconciliation. |
| A10 | There is a single, implicit merchant (no authentication). | Not in the brief. In production, payments and idempotency keys would be scoped per merchant to prevent IDOR (reading another merchant's payment by guessing its id). |

---

## 3. API contract

The API follows **Checkout.com's public API conventions** where they don't conflict with the brief: snake_case JSON, `201 Created` for every payment that reached the bank (including declines), `422` with machine-readable error codes for invalid requests, and an idempotency-key header.

### 3.1 `POST /api/payments`

**Headers**
| Header | Required | Notes |
|---|---|---|
| `Idempotency-Key` | Optional | 1-255 printable ASCII characters, without commas. The IETF draft name; Checkout's equivalent is `Cko-Idempotency-Key`. See §6. |

**Request**
```json
{
  "card_number": "2222405343248877",
  "expiry_month": 4,
  "expiry_year": 2027,
  "currency": "GBP",
  "amount": 1050,
  "cvv": "123"
}
```

**Validation** (all errors are collected and returned together)
| Field | Rule | Error code |
|---|---|---|
| `card_number` | required, 14-19 chars, digits only | `card_number_required`, `card_number_invalid` |
| `expiry_month` | required, 1-12 | `expiry_month_required`, `expiry_month_invalid` |
| `expiry_year` | required, 4 digits | `expiry_year_required`, `expiry_year_invalid` |
| month + year | not in the past (A2) | `card_expired` |
| `currency` | required, one of GBP/USD/EUR | `currency_required`, `currency_not_supported` |
| `amount` | required, integer > 0 | `amount_required`, `amount_invalid` |
| `cvv` | required, 3-4 chars, digits only | `cvv_required`, `cvv_invalid` |

**Strict parsing**
- A `null`, absent or empty string is **missing** (`_required`). Anything else that breaks a rule, including whitespace, is `_invalid`.
- "Digits" means ASCII `0-9` (`char.IsAsciiDigit`). `char.IsDigit` also accepts digits from other scripts, and a `^[0-9]{3}$` regex accepts a trailing newline.
- A field of the **wrong type or out of range** (`"amount": 10.5`, `"amount": "100"`, `"amount": 2147483648`, a numeric `card_number`) is a validation failure: `422 Rejected` with that field's `_invalid` code (`currency_not_supported` for currency). The brief lists "must be an integer" as a validation rule. Parsing stops at the first such field, so only that code is returned.
- **Broken JSON syntax**, a missing body, a non-object body, duplicate properties or a property name that can't be decoded are `400`. Unknown extra properties are ignored.
- JSON options: `NumberHandling = Strict` (the web default accepts `"100"` as a number) and `AllowDuplicateProperties = false` (the default silently keeps the last value).
- The request body is capped at 16 KB (`413` above that). The Kestrel default is about 30 MB.

**Responses**
| Outcome | HTTP | Body |
|---|---|---|
| Authorized | `201 Created` + `Location: /api/payments/{id}` | `PaymentResponse`, `status: "Authorized"` |
| Declined | `201 Created` + `Location` | `PaymentResponse`, `status: "Declined"` |
| Rejected (validation) | `422 Unprocessable Entity` | ProblemDetails, `payment_status: "Rejected"`, `error_codes` |
| Malformed JSON | `400 Bad Request` (`413` if over 16 KB, `415` if not JSON or the charset doesn't exist) | ProblemDetails |
| Idempotency key reused with a different body | `422` | ProblemDetails, `error_codes: ["idempotency_key_reused"]` |
| Same key still in flight | `409 Conflict` + `Retry-After` | ProblemDetails |
| Bank unavailable, or it refused our request | `502 Bad Gateway` | ProblemDetails, `error_codes: ["bank_unavailable"]` (nothing was charged) |
| No usable answer from the bank | `504 Gateway Timeout` | ProblemDetails, `error_codes: ["payment_outcome_unknown"]` |

`PaymentResponse`:
```json
{
  "id": "0194a3c2-7f1e-7b6a-9d2c-3e4f5a6b7c8d",
  "status": "Authorized",
  "card_number_last_four": "8877",
  "expiry_month": 4,
  "expiry_year": 2027,
  "currency": "GBP",
  "amount": 1050
}
```
- `id` is a **UUIDv7** (`Guid.CreateVersion7()`). It sorts by creation time, which suits future DB indexes and log correlation.
- `card_number_last_four` is a **string**, so `"0123"` keeps its leading zero (the template's `int` was a bug).

Rejected example:
```json
{
  "type": "https://tools.ietf.org/html/rfc4918#section-11.2",
  "title": "Payment rejected",
  "status": 422,
  "request_id": "4bf92f3577b34da6a3ce929d0e0e4736",
  "error_type": "request_invalid",
  "error_codes": ["card_number_invalid", "card_expired"],
  "payment_status": "Rejected"
}
```
The body is RFC 9457 ProblemDetails with Checkout's `request_id`, `error_type` and `error_codes` fields ([Checkout API docs](https://www.checkout.com/docs/developer-resources/codes/error-codes)). Each error code names its field, so no separate per-field map is needed. `request_id` is the W3C trace id, so a support ticket leads straight to the trace.

> **Decision: 422 for Rejected.** The brief doesn't specify a status code, so we follow Checkout's style. 422 matches Checkout's `request_invalid` behaviour and separates "your JSON is broken" (400) from "your payment details are invalid" (422).

> **No Luhn check (deliberate).** The brief doesn't ask for one, and the simulator chooses its outcome from the card's last digit. A Luhn check would reject most test cards a reviewer is likely to type.

### 3.2 `GET /api/payments/{id}`
| Outcome | HTTP |
|---|---|
| Found | `200 OK` + `PaymentResponse` |
| Not found | `404 Not Found` (ProblemDetails) |

### 3.3 Operational endpoints
| Endpoint | Purpose |
|---|---|
| `GET /health/live` | Process is up (no dependencies checked). |
| `GET /health/ready` | Ready to serve. It does **not** hard-depend on the bank, because a bank outage shouldn't pull every instance out of the load balancer. Bank health is shown through metrics and alerts instead. |
| `GET /openapi/v1.json` + `/scalar` (dev only) | Built-in .NET 10 OpenAPI document and Scalar UI. These replace Swashbuckle, which was dropped from the .NET 9+ templates. The document lists every validation rule in §3.1 except expiry, and the extra error fields. |

---

## 4. Architecture

### 4.1 Shape
There is **one deployable API project**, organised **by feature** (vertical slice), with a small domain model. A multi-project "Clean Architecture" split would be over-engineering for two endpoints. The boundaries below are enforced by interfaces and folder structure, not by assemblies.

```
src/PaymentGateway.Api/
  Program.cs                      # composition root only
  ApiDocumentation.cs             # OpenAPI document
  Payments/                       # the feature
    PaymentsEndpoints.cs          # Minimal API route group, TypedResults
    Contracts/                    # ProcessPaymentRequest, PaymentResponse (wire models)
    ProcessPaymentValidator.cs    # pure, TimeProvider-injected, returns all errors
    PaymentProcessor.cs           # application service: orchestrates the flow
    Domain/                       # Payment, PaymentStatus, CardNumber, ExpiryDate, SupportedCurrencies
    Persistence/                  # IPaymentRepository, InMemoryPaymentRepository
  AcquiringBank/                  # IAcquiringBank, BankSimulatorClient, options, wire DTOs
  Idempotency/                    # IIdempotencyStore, InMemoryIdempotencyStore, fingerprinting
  Observability/                  # PaymentsTelemetry (Meter + ActivitySource), LogMessages, OTel setup
  Errors/                         # Unreadable bodies → ProblemDetails, request_id
```

### 4.2 Component view
```mermaid
flowchart LR
  M[Merchant] -->|HTTPS JSON| E[PaymentsEndpoints]
  E --> P[PaymentProcessor]
  P --> I[(IIdempotencyStore)]
  P --> V[ProcessPaymentValidator]
  P --> B[IAcquiringBank]
  P --> R[(IPaymentRepository)]
  B -->|HTTP + resilience| S[Bank simulator<br/>Mountebank :8080]
  P -. logs / metrics / spans .-> O[OpenTelemetry SDK]
  O -->|OTLP| C[Collector → Grafana LGTM]
```

### 4.3 Process-payment flow
```mermaid
sequenceDiagram
  participant M as Merchant
  participant G as Gateway
  participant IS as IdempotencyStore
  participant BK as Bank
  participant DB as Repository
  M->>G: POST /api/payments (Idempotency-Key: k)
  G->>IS: TryBegin(k, fingerprint)
  alt completed earlier with same fingerprint
    IS-->>G: stored response
    G-->>M: replay (same status/body, Idempotent-Replayed: true)
  else same key, different fingerprint
    G-->>M: 422 idempotency_key_reused
  else in flight
    G-->>M: 409 Conflict
  else new
    G->>G: validate (all rules)
    alt invalid
      G->>IS: Release(k)
      G-->>M: 422 Rejected
    else valid
      G->>BK: POST /payments
      alt authorized / declined
        G->>DB: Save(Payment)
        G->>IS: Complete(k, response)
        G-->>M: 201 Created
      else unavailable / refused
        G->>IS: Release(k)
        G-->>M: 502
      else unknown (timeout, dropped connection)
        G->>IS: Release(k)
        G-->>M: 504 (outcome unknown, alert)
      end
    end
  end
```

**Ordering note:** the idempotency lookup happens **before** validation. A replay must return the original result even if the request would now fail validation, for example because the card has since expired.

### 4.4 Key types
- **`CardNumber`** is a value object. Its `ToString()` returns `************8877` and it exposes `LastFour`. The raw PAN is only reachable through an explicit `Reveal()` used in one place: building the bank request. This makes accidental logging of the PAN hard.
- **`PaymentDetails`** is what the validator returns when every rule passes: parsed, non-null values ready for the bank. It carries the CVV, so it's a class, not a record (a record's generated `ToString()` prints every property). `ProcessPaymentRequest` overrides `ToString()` for the same reason.
- **`ExpiryDate(Month, Year)`** has `IsExpiredAt(DateTimeOffset)`.
- **`SupportedCurrencies`** is a static allow-list (GBP, USD, EUR). Amount and currency stay as plain fields; a `Money` type adds nothing at this size.
- **`Payment`** is immutable: `Id, Status, CardLastFour, Expiry, Currency, Amount, AuthorizationCode?, CreatedAt`. It **never holds the PAN or CVV**. PCI DSS forbids storing CVV after authorisation, and we have no reason to store the PAN.
- **`BankAuthorizationResult`** is a record holding `Outcome` (Authorized / Declined / Unavailable / Unknown / Rejected) plus `AuthorizationCode?`. Expected outcomes are **values, not exceptions**. Exceptions are kept for bugs.

### 4.5 Acquiring bank client
- Typed `HttpClient` (`AddHttpClient<IAcquiringBank, BankSimulatorClient>`). Base URL comes from `BankSimulatorOptions`, validated at startup (`ValidateDataAnnotations().ValidateOnStart()`). It must be an absolute http or https URL. A path in it is kept.
- Maps the domain to the wire format: `expiry_date` = `MM/yyyy`, snake_case.
- **A merchant disconnecting doesn't cancel the bank call.** `IAcquiringBank.AuthorizeAsync` takes no cancellation token, so nobody can wire one up by mistake. Once a payment is sent, we wait for the outcome and store it. Cancelling could leave a customer charged with no record. The bank timeouts still bound the wait.
- Response mapping. The question each time is **could the card have been charged?**

  | Bank response | Outcome | Merchant gets |
  |---|---|---|
  | `2xx` with `authorized: true` / `false` | Authorized / Declined | 201 |
  | `503`, failed to connect (including a connect timeout), circuit open, concurrency limit | Unavailable: nothing was charged | 502 |
  | Timeout, connection dropped after sending, any `3xx`, any other `5xx`, unreadable `2xx` | Unknown: may have been charged | 504 |
  | `400` or any other `4xx` | Rejected: **our bug**, logged at Error | 502 |
- **Resilience** (`Microsoft.Extensions.Http.Resilience`, Polly v8) via `AddStandardResilienceHandler`:
  - **Retries disabled for POST** (`Retry.DisableForUnsafeHttpMethods()`). Payment authorisation isn't idempotent at the bank, and a blind retry could double-charge. Retries belong to the merchant, made safe by our idempotency key.
  - The handler's built-in concurrency limiter throws `RateLimiterRejectedException` under heavy load. It maps to Unavailable (502), since the bank was never called.
  - **Redirects aren't followed.** A redirected POST would send card data to an address we didn't choose. A `3xx` counts as Unknown, because a bank could redirect after charging the card.
  - The timeout is set by `BankSimulator:Timeout` (5s). `HttpClient.Timeout` is set to three times that, because the resilience timeouts stop once the headers arrive and wouldn't catch a body that stalls.
  - Connecting may take up to half of `BankSimulator:Timeout`. Without its own limit, an unreachable bank would hit the attempt timeout and be reported as Unknown, although nothing was sent. The circuit breaker is set to count connect timeouts as failures, which it doesn't do by default.
  - Circuit breaker on (failure ratio over a sampling window). Polly emits resilience metrics that we alert on. It doesn't count responses that stall after their headers (§13).

### 4.6 Concurrency and storage
- `InMemoryPaymentRepository` uses a `ConcurrentDictionary<Guid, Payment>` (the template's `List<T>` wasn't thread-safe and lookups were O(n)).
- `InMemoryIdempotencyStore` keeps a dictionary of keys and a queue of expiry times under **one lock**, so a key can only be claimed once. Every operation is O(1), so the lock is held far more briefly than the bank call it protects.
- Completed keys go into the FIFO **expiry queue**. Every key has the same TTL, so the oldest is always at the head, and each new request removes expired keys from the front. Evicting only when a key is looked up again would leak memory, because most keys are never reused.
- The in-flight marker is released in a `finally` unless the payment completed, so an unexpected exception can't lock a key. If the exception came after the bank authorised the payment, a retry could charge the card twice (§13).
- Both are registered behind interfaces as singletons. In production, Postgres (unique constraint on the idempotency key, per merchant once auth exists) and Redis (`SET NX PX`) would replace them.

### 4.7 Time and space complexity

`N` = stored payments, `K` = idempotency keys completed in the last 72 hours, `b` = request body size (capped at 16 KB).

| Operation | Time | Notes |
|---|---|---|
| Parse, fingerprint and validate | O(b) | Every byte must be read once, so this can't be improved. Bounded by the cap. |
| Idempotency lookup | O(1) average | Hash lookup |
| Expired-key cleanup | O(1) amortised | Each key is queued once and removed once |
| Store a payment, or `GET` by id | O(1) average | The template's `List` scan was O(N) |

| Data | Space | Notes |
|---|---|---|
| Payments | O(N) | Unavoidable: every payment must stay retrievable. Grows until restart (§13). |
| Idempotency keys | O(K) | Bounded by 72 hours of traffic, not by total traffic |

This is asymptotically optimal for the requirements. In practice, the bank's network call dominates latency, and it is awaited asynchronously so it doesn't hold a thread. The real scaling limit is state held in one process, not algorithmic cost.

---

## 5. Error handling
- `RouteHandlerOptions.ThrowOnBadRequest = true` in every environment, so binding failures reach our handler. By default this is on only in Development.
- `AddProblemDetails()` + one `IExceptionHandler` for unreadable request bodies. Any other exception gets the framework's generic `500` ProblemDetails. No stack traces or internals leak, even in Development.
- A wrong type and broken JSON raise the same exception. Its inner exception tells them apart: a wrong type is `422`, broken JSON is `400`.
- An unknown charset in `Content-Type` is a `415`. The framework reports it as a plain `InvalidOperationException`, which would otherwise be a `500` and count against our availability.
- `UseStatusCodePages()` gives empty errors, such as an unknown URL, the same ProblemDetails format.
- Expected failures (validation, bank outcomes, idempotency conflicts) are mapped explicitly in the endpoint (`Results<Created<PaymentResponse>, ProblemHttpResult>`). Errors use `TypedResults.Problem`, because `TypedResults.UnprocessableEntity` sends `application/json` instead of the standard `application/problem+json`. `ProducesProblem` lists each error in the OpenAPI document.
- Every error response carries `request_id` (the W3C trace id), so a merchant support ticket links straight to the trace in Grafana.
- **The `Accept` header is ignored**, because the API only answers in JSON. Otherwise ASP.NET Core leaves `request_id` out of errors, or sends them as plain text, when the header rules out JSON.

---

## 6. Idempotency

| Aspect | Design |
|---|---|
| Header | `Idempotency-Key`, optional (as at Checkout). 1-255 printable ASCII characters without commas. Anything else, including an empty value → 400 `idempotency_key_invalid`. Commas are refused because a header sent twice arrives as `k,k`, which would otherwise count as a new key. Ignoring it would leave the merchant unprotected without knowing. |
| Scope | Global (single implicit merchant). Would become `(merchant_id, key)` with merchant auth. |
| Fingerprint | SHA-256 of the parsed request **without the CVV**, so whitespace and property order don't matter. A CVV must not be kept after authorisation, and it could be brute-forced from the hash. So a request that reuses a key and changes only the CVV gets the original payment back. Held in memory only. **If the store were persisted, switch to HMAC-SHA256 with a secret key**, because the body contains a PAN and an unkeyed hash of a PAN can be brute-forced. |
| Same key + same fingerprint, completed | Return the **stored payment** with the same status code, body and `Location`, plus `Idempotent-Replayed: true`. The bank is not called again. |
| Same key + different fingerprint | `422` `idempotency_key_reused`. |
| Same key, first request still in flight | `409 Conflict` `idempotency_key_in_progress` + `Retry-After: 1`. |
| What is cached | Only 2xx outcomes, which are the ones that **created a payment** (201). This matches Checkout, which doesn't cache 4xx/5xx. Rejections are deterministic, so they're simply re-evaluated. 502/504 **release** the key so the merchant can retry. |
| Header name | We use the IETF-standard `Idempotency-Key`. Checkout's own API uses `Cko-Idempotency-Key` with the same semantics; the README notes the difference. |
| TTL | 72 hours ([Checkout's documented window](https://www.checkout.com/docs/developer-resources/api/idempotency)), evicted through an expiry queue (§4.6). |
| Observability | Counter `payment_gateway.idempotency.outcomes{result=new|replayed|conflict|mismatch}`. |

**Known limitation (documented in the README):** a 504 releases the key even though the bank may have authorised the payment. So does an unexpected exception after the bank has answered, such as a failure to store the payment, which the merchant sees as a 500. In both cases a retry could charge the card twice. A production system would record a `Pending` payment before calling the bank, reconcile with the acquirer (status query or bank-side idempotency key), and resolve it asynchronously.

---

## 7. Security and compliance
1. **No PAN or CVV at rest, in logs, in traces or in metrics.** This is enforced by:
   - The `CardNumber` value object with a masked `ToString()`.
   - `[LoggerMessage]` source-generated logs whose signatures only accept safe fields, so there is nowhere to pass a PAN. (A redaction library such as `Microsoft.Extensions.Compliance.Redaction` would be redundant here. It's worth adding once many teams log payment objects.)
   - No HTTP logging, so no request or response is ever written to a log (§8.1). OTel HTTP instrumentation doesn't capture bodies.
   - Request spans record the route (`/api/payments/{id:guid}`) instead of the URL, because a caller could put a card number in the URL. URLs that match no route are recorded as `unknown`.
   - **Tests** (`CardDataTests`) that send every kind of request, including malformed ones, with every log level on and a bank that echoes the card data back. They assert that the PAN and CVV never appear in logs, spans, responses or the telemetry sent to the collector. A separate test puts the PAN in the URL. It uses the configured log levels, because ASP.NET Core logs every URL below Warning.
2. Only the last four digits are returned (brief requirement).
3. HTTPS redirection and HSTS outside development. HSTS is added as the response starts, because the exception handler clears headers that were set earlier. The redirect needs to know the public HTTPS port, so `appsettings.json` sets `https_port` to 443 (override it with the `HTTPS_PORT` environment variable). Without it ASP.NET Core only logs a warning and serves plain HTTP. The container runs as non-root on a chiseled/distroless base image.
   - **Behind a proxy that handles HTTPS, set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`.** The proxy calls the gateway over HTTP, so without this every request is redirected forever. The gateway then believes the proxy's `X-Forwarded-Proto` header, so health checks that skip the proxy must send `X-Forwarded-Proto: https` too. It's off by default because it trusts that header from any caller, which is only safe when nothing but the proxy can reach the gateway.
4. No authentication (see non-goals). This is the most important gap for production, and the README says so.
5. Dependencies: avoid packages that recently went commercial (MediatR, AutoMapper, FluentAssertions v8+). None are needed here.

---

## 8. Observability

**Approach:** instrument with **OpenTelemetry** (vendor-neutral) and ship over OTLP. Locally that goes to **Grafana LGTM** (`grafana/otel-lgtm`: OTel Collector + Prometheus + Loki + Tempo + Grafana in one container), behind a compose profile. Dashboards and alert rules are **provisioned as code** from `observability/`.

> **Why not Datadog?** It's a common choice for payments platforms, but a reviewer can't run it without an account and API key. Because the code only speaks OTLP, switching to Datadog only touches the exporter (the Datadog Agent and DDOT collector accept OTLP). The alert rules below map one-to-one onto Datadog monitors, which would be managed in Terraform. The README covers this.

### 8.1 Logs
- Built-in `ILogger` with `[LoggerMessage]` source generators (zero-alloc, compile-time templates) and the OTel logs exporter. Locally the console uses the JSON formatter.
- **Each payment attempt logs exactly one event**, which says what happened: processed, rejected, bank unavailable, outcome unknown, refused by the bank, replayed, key in progress or key reused. The processed event has `PaymentId`, `Status`, `Currency`, `Amount` and `BankDurationMs`. Trace and span ids are attached automatically.
- The framework's own logs are kept at Warning, so they don't bury these events.
- **ASP.NET Core's HTTP logging is deliberately off.** The method, route, status and duration of every request are already on its span and in `http.server.request.duration`. A second log line would repeat them, and HTTP logging can also be configured to record URLs, headers and bodies, which is where card data would be. The cost is that reading a payment, and a request refused before it counts as a payment (broken JSON, an invalid idempotency key), leave a span and a metric but no log line. So they can't be seen without a telemetry collector.
- Level policy:
  - **Information:** business outcomes, including declines and rejections. These are normal, not errors.
  - **Warning:** bank unavailable, circuit open, idempotency conflict or mismatch.
  - **Error:** bank 400 (our bug), unknown bank outcome, unhandled exceptions.
- Rejections log **error codes only**, never field values.

### 8.2 Metrics
Custom metrics come from a `Meter` created through `IMeterFactory`, following OTel semantic-convention naming:

| Instrument | Type | Tags |
|---|---|---|
| `payment_gateway.payments.processed` | Counter | `status` (authorized/declined/rejected/failed), `currency`. Replays aren't counted, because no new payment was attempted. |
| `payment_gateway.bank.request.duration` | Histogram (s) | `outcome` |
| `payment_gateway.idempotency.outcomes` | Counter | `result` |

Built-in metrics we get for free: `http.server.request.duration` (ASP.NET Core), `http.client.request.duration` (HttpClient), .NET runtime metrics, and Polly resilience events (circuit-breaker state changes).

**Cardinality rule:** never tag with `payment_id`, card data or amounts. `currency` is only tagged when it's on the allow-list, otherwise it's `unsupported`. Callers control that field, so raw values could create unlimited time series. High-cardinality fields belong in logs and traces.

### 8.3 Traces
- ASP.NET Core + HttpClient auto-instrumentation, plus a custom `ActivitySource` span `payment.process` with attributes `payment.id`, `payment.status`, `payment.currency` and `idempotency.result`.
- **Every request is traced**, whatever the caller's `traceparent` says. By default OpenTelemetry follows the caller's sampling flag, so a merchant could turn off tracing for their payments and `request_id` would lead nowhere. Health checks are the only exception.
- Exemplars link latency histogram spikes to traces. Trace ↔ logs correlation in Grafana goes through `trace_id`.

### 8.4 SLIs and SLOs (initial)
| SLI | Target |
|---|---|
| Availability: share of `POST /api/payments` responses that aren't 5xx | 99.9% over 30 days |
| Latency: `POST /api/payments` p99 (gateway including bank) | < 1s |
| Bank health: share of bank calls that are Unavailable or Unknown | < 1% |

### 8.5 Alerts
Alerts are provisioned as Grafana alert rules in `observability/grafana/alerting/`. Each has a severity, a `for` duration (to avoid flapping), a summary, and a `runbook_url` pointing to `docs/runbooks/*.md`.

Five alerts, each tied to a distinct failure mode. Fewer, well-chosen alerts beat many noisy ones.

| Alert | Condition (PromQL sketch) | For | Severity | Why it matters |
|---|---|---|---|---|
| **AcquiringBankUnavailable** | bank `outcome=~"unavailable\|unknown"` rate / total bank rate > 5% | 2m | critical (page) | Merchants can't take payments. Also covers an open circuit breaker, which surfaces as `unavailable`. |
| **GatewayHigh5xxRate** | `http.server.request.duration` count with `status>=500` / total > 1% | 5m | critical | Availability SLO at risk. |
| **AuthorizationRateDrop** | authorized / (authorized + declined) < 60% | 10m | warning | **Business signal.** A drop in acceptance rate is usually an issuer, acquirer or integration problem, and costs merchants revenue. |
| **PaymentLatencyHigh** | p99 `POST /api/payments` > 1s | 10m | warning | Latency SLO at risk, often an early sign of bank degradation. |
| **GatewayNotReporting** | `absent_over_time` of a .NET runtime metric over 2 minutes | 1m | critical | The gateway is down, or we can't see it. The other alerts treat missing data as no traffic, so without this one they would all look healthy. |

Considered and left out: a separate circuit-open alert (duplicates AcquiringBankUnavailable), bank-400 (logged at Error; one occurrence is a bug to fix rather than a page) and a rejection-spike alert (a per-merchant concern once auth exists).

**Demo:** the bank simulator returns 503 for any card ending in `0`. The k6 `alert-demo` scenario (§9.3) sends a mix of card endings, so `AcquiringBankUnavailable` fires live after about two and a half minutes. Then follow alert → dashboard → exemplar trace → correlated logs. `GatewayHigh5xxRate` follows if the traffic continues for over 5 minutes. `AuthorizationRateDrop` only shows as pending, because it waits 10 minutes.

**Routing:** critical alerts go to an on-call contact point and the rest to a team channel. Both are placeholder addresses, because there is nobody to page.

### 8.6 Dashboard
`observability/grafana/dashboards/payment-gateway.json`:
- **Row 1:** request rate, error rate, p50/p95/p99 latency.
- **Row 2:** payments by status, authorisation rate, rejection reasons (from logs).
- **Row 3:** bank latency and outcome breakdown, circuit state.
- **Row 4:** idempotency outcomes, and a live log panel filtered to Warning and above.

The alert thresholds are drawn on the panels they belong to, and each alert links to a panel. GatewayNotReporting has no threshold, so it links to the request rate.

---

## 9. Testing strategy

| Layer | Project | Tooling | What |
|---|---|---|---|
| Unit | `PaymentGateway.Api.UnitTests` | xUnit v3, `FakeTimeProvider`, hand-written fakes | Validator (table-driven boundaries: 13/14/19/20-digit PANs, CVV 2/3/4/5, current-month expiry, Dec→Jan rollover, unsupported currencies, all-missing). `PaymentProcessor` (each bank outcome, nothing stored on reject/502, last four only). Idempotency store (replay, mismatch, concurrent `TryBegin`, TTL). `CardNumber` masking. Bank client mapping via a stub `HttpMessageHandler`. |
| Integration | `PaymentGateway.Api.IntegrationTests` | `WebApplicationFactory<Program>`, fake `IAcquiringBank`, `FakeLogCollector`, `MetricCollector<T>` | HTTP contract: 201 + Location, 422 shape, 400 malformed, 404, 502/504, snake_case, replay header, 409. **PAN/CVV never in logs.** Metrics emitted with the right tags. |
| End-to-end | `PaymentGateway.Api.EndToEndTests` | `WebApplicationFactory` pointed at the **real Mountebank simulator** (docker compose) | Card ending odd → Authorized, even → Declined, `0` → 502. Contract check that our wire format satisfies the simulator. |
| Performance | `tools/k6/payments.js` | k6 (container) against the running API | Latency and error thresholds under concurrent load (§9.3) |
| Security scan | `tools/zap/` | OWASP ZAP (container) against the running API | Automated attacks driven by the OpenAPI document (§9.4) |

Notes:
- Prefer hand-written fakes over mocking libraries for a codebase this size. They read better and don't tie tests to the implementation.
- Assertions use xUnit `Assert` (or Shouldly). Avoid FluentAssertions v8 because of its licence change.
- The layers follow the **testing pyramid**: many fast unit tests, fewer integration tests over HTTP, and a handful of end-to-end tests against the simulator.

### 9.1 Coverage: 100% line and branch, enforced

```bash
./tools/coverage.sh     # exits non-zero below 100% line or branch coverage
```

- It runs the unit and integration suites, merges their results and writes an HTML report to `artifacts/coverage`. No Docker needed. CI runs the same script.
- Tooling: `coverlet.MTP` in **OpenCover** format, merged and gated by ReportGenerator. Cobertura is the more common format, but it only records "1 of 2 branches", so merging two suites that each cover a different half under-reports.
- Settings live in `test/testconfig.json`, shared by every test project. They replace coverlet's defaults, which skip compiler-generated code and so **hide every lambda**: an untested endpoint lambda still scored 100%.
- Endpoint handlers are **named methods, not inline lambdas**. A one-line lambda shares its line with the `MapPost` call, so line coverage can't tell that it never ran.
- End-to-end tests don't count towards the number, so coverage never depends on the simulator.
- **No `[ExcludeFromCodeCoverage]`** on our code. Only generated code (`obj/`) is excluded. A branch that can't be tested gets simplified or removed.
- 100% proves that every branch *ran*, not that its result was *checked*. The edge cases below cover that gap.

### 9.2 Edge cases and extreme inputs

| Area | Cases |
|---|---|
| Card number, CVV | Empty, whitespace, inner spaces or dashes, trailing newline, non-ASCII digits, all zeros, leading zeros kept, 10,000 characters, sent as a number |
| Expiry | Months 0, 13, -1; years 0, 99, 10000; `12/9999` (naive date arithmetic overflows); last instant of the expiry month and first instant of the next, in UTC |
| Amount | 0, -1, 1, `int.MaxValue`, `int.MaxValue + 1`, 10.5, `1e2`, `"100"`, `null` |
| Currency | `gbp`, `" GBP"`, `GB`, `GBPP`, a valid ISO code we don't support (`JPY`) |
| JSON body | Empty, `null`, `[]`, truncated, duplicate property, unknown property, wrong content type, over 16 KB |
| Payment id | Not a GUID, empty GUID, unknown GUID |
| Idempotency | Key of 1, 255 and 256 characters, non-ASCII key, header sent twice, 100 parallel requests with one key (exactly one bank call), just before and at the 72-hour expiry, same JSON with different whitespace or property order, key released after an unexpected exception, memory drops after expiry |
| Bank | 200 with an empty or invalid body, missing `authorized`, unexpected 3xx/4xx, connection refused, slow response, merchant disconnects mid-call, circuit open |

### 9.3 Performance tests (k6)

One script, three scenarios. It doubles as the traffic generator for the alert demo.

| Scenario | Load | Passes when | Runs |
|---|---|---|---|
| `smoke` | Light, ~30 seconds | No unexpected statuses, p99 under the SLO (< 1s, §8.4) | Every PR |
| `load` | Ramp up, hold, ramp down, ~3 minutes | Same thresholds. Parallel requests sharing an idempotency key only ever produce one payment id. | On demand |
| `alert-demo` | Steady, with ~30% of cards ending in `0` | No threshold: the failures are the point | On demand, for the review |

`smoke` and `load` don't use cards ending in `0`. Those 503s would open the circuit breaker, and we'd be measuring fast failures instead of payments.

**What the numbers mean:** one instance, in-memory storage and a mock bank on the same machine. They catch regressions and concurrency bugs. They aren't a capacity figure for production.

### 9.4 Security scan (OWASP ZAP)

ZAP reads the OpenAPI document and attacks every endpoint with injection, malformed-input and information-leak checks. It runs against the API and the bank simulator in CI, never against anything we don't own.

- The build fails on any finding of low risk or above, and none are accepted. ZAP's script leaves out informational findings.
- **The scan has to reach our code to be worth anything.** On its own, ZAP sent payments that were all rejected as invalid, and looked up a payment id that never matched the route, and still reported success. `tools/zap/zap.properties` gives it valid details to start from, and `scan.sh` gives it the id of a real payment. The scan fails if fewer than 10 payments were processed, or if ZAP never retrieved one.
- ZAP also attacks the URL path, which it doesn't do by default, because that is where the payment id is.
- The API publishes OpenAPI 3.0, because ZAP misreads types in .NET's default, 3.1, and sent amounts as text.
- ZAP's self-update is off, so a result only changes when we change its version.
- It adds to the abuse cases in §9.2 and the dependency, secret and image scans in §10.
- **This isn't a penetration test.** A scanner finds known patterns. It can't find business-logic flaws or chain weaknesses together the way a skilled tester does. A real pen test needs a deployed environment and an independent specialist, so it's future work (§13).

---

## 10. Pipelines (CI)

GitHub Actions, `.github/workflows/ci.yml`, triggered on pull requests and pushes to `main`. All actions are pinned to commit SHAs, and permissions are least-privilege.

```mermaid
flowchart LR
  L[lint<br/>ShellCheck · hadolint · actionlint · zizmor]
  B[build and test<br/>format · build · C# lint<br/>unit + integration tests, 100% coverage<br/>e2e tests against the simulator]
  E[security<br/>vulnerable packages · gitleaks]
  L & B & E --> F[container<br/>build · Trivy · ZAP · k6 smoke<br/>push to GHCR on main]
```

- **The image that is published is the one that was tested.** The container job builds it once, scans it, attacks it with ZAP, runs the k6 smoke test against it, and only then pushes it. Pull requests do everything except the push.
- The security checks are scripts (`./tools/security.sh`, `./tools/zap/scan.sh`), so they run the same way locally.
- `global.json` pins the SDK. `Directory.Packages.props` gives central package management, and NuGet lock files make restores reproducible.
- NuGet audit warnings (`NU1900`-`NU1905`) are the one exception to warnings as errors. A new advisory, or an unreachable audit source, would otherwise break `dotnet restore` on unchanged code. Use plain `dotnet build`: the `-warnaserror` flag overrides this exception. The security job is the gate for vulnerable packages.
- **Linting** covers every language in the repo:
  - **C#:** the .NET SDK analyzers (`latest-recommended`) and the style rules in `.globalconfig` run as part of `dotnet build`, where any warning is an error. The rules are in `.globalconfig` because `.editorconfig` mustn't be changed.
  - **Shell scripts, Dockerfile and workflows:** `./tools/lint.sh` runs ShellCheck, hadolint, actionlint (mistakes in workflows) and zizmor (security problems in workflows, such as unpinned actions). Images are pinned by digest, so results only change when we change them.
- Test results, coverage and scanner output are published to the job summary. The repo is private, and Code Security isn't assumed, so nothing depends on the Security tab. CodeQL can be added if that changes.
- The pipeline runs for real on every PR to the private repo. One deliberately failing PR shows that the gates catch problems.
- `dependabot.yml` covers NuGet, GitHub Actions and Docker with one grouped pull request each per week. It waits 7 days before taking a new release, in case the release is faulty or compromised. Images named in `tools/*.sh` and `ci.yml` are outside its reach and are updated by hand.
- Deployment (CD) is out of scope. The README describes the next step: staging deploy, canary gated on the §8.5 alerts, and automatic rollback.

---

## 11. AI signals

Checkout says *"an AI-first mindset ... [is] now fundamental to how we hire and assess top talent"*. Its engineers use an in-house AI agent and measure its impact ([Checkout blog, July 2026](https://www.checkout.com/blog/operationalizing-ai-in-engineering-and-beyond)). We mirror that, at the scale of a take-home:

1. **AI-assisted engineering, disciplined and measured** (implemented)
   - `AGENTS.md` (read by Claude Code, Copilot, Cursor and others) encodes the build/test commands, conventions and **hard rules** ("never log PAN/CVV", "no retries on bank POST", "expected failures are values, not exceptions"). `CLAUDE.md` imports it.
   - `docs/ai-usage.md` records what AI was used for, what was human-designed or reviewed, how outputs were verified, and **simple measurements**: AI involvement per PR, and issues caught by gates or review.
   - Guardrails are **machine-checked**, not trusted: the PAN-in-logs test, analyzers with warnings as errors, format checks and CI gates apply to AI-written code like any other.
   - **Explainability:** AI-written code is only merged once we can explain it. We're accountable for every line, whoever typed it.
   - Every PR gets a human review before merging, whoever (or whatever) wrote the code.
2. **AI in the product** (README future work): a pre-authorisation risk-scoring hook (`IRiskAssessor`) feeding fraud and risk signals, in the spirit of Checkout's Intelligent Acceptance; acceptance-rate optimisation.
3. **AI in operations** (README future work): anomaly-detection alerts (Grafana ML / Datadog Watchdog) on authorisation rate per issuer or BIN, instead of static thresholds.

---

## 12. Key decisions (ADR summary)

| Decision | Choice | Alternatives considered | Why |
|---|---|---|---|
| Runtime | .NET 10 LTS | .NET 11 (STS, Nov 2026) | LTS is the right default for payments infrastructure. The SDK is already installed. |
| API style | Minimal APIs + `TypedResults` | Keep template controllers | Current .NET guidance for new HTTP APIs, accurate OpenAPI, less ceremony. The template README allows changing the structure. |
| Structure | Single project, feature folders | Clean Architecture, 4 projects | The brief warns against over-engineering. Interfaces give the seams that matter. |
| Merchant auth | Not implemented (documented as next step) | API-key auth handler | Not in the brief, and it would change the API contract reviewers test against. |
| PCI-safe logging | Masked `CardNumber` + typed `[LoggerMessage]` + a test | `Microsoft.Extensions.Compliance.Redaction` | Same guarantee with less machinery. The test is what actually enforces it. |
| Validation | Hand-written validator returning error codes | FluentValidation, DataAnnotations | Needs `TimeProvider` and Checkout-style error codes. ~60 lines, no dependency. |
| JSON | snake_case | camelCase (template default) | Matches Checkout's API and the bank's wire format. |
| Rejected status | 422 | 400 | The brief doesn't say, so we follow Checkout's `request_invalid` style. Separates malformed (400) from invalid (422). |
| Bank retries | None on POST; timeout + circuit breaker | Standard retry | Avoids double authorisation. Merchants retry safely via idempotency. |
| Unclear bank failures | 504 "unknown" for anything that could have followed a charge; 502 only when nothing was charged | Treat every 5xx and connection error as unavailable | A merchant told "no payment was made" will retry. If the card was already charged, that's a double charge. |
| Idempotency placement | Application service (`PaymentProcessor`) | HTTP middleware/filter | Must be atomic with payment creation and aware of domain fingerprinting. Testable without HTTP. |
| Telemetry | OpenTelemetry → OTLP | Vendor SDK (Datadog) | Vendor-neutral, and reviewers can run it locally. |
| Trace sampling | Trace every request | Follow the caller's sampling flag (the OpenTelemetry default) | `request_id` must always lead to a trace. At high volume, sample in the collector and keep every error. |
| Local o11y stack | `grafana/otel-lgtm` | Separate collector, Prometheus, Loki, Tempo and Grafana containers | One container, full feature set, much less config to review. |
| HTTP request logging | Off; spans and metrics cover it | `UseHttpLogging`, limited to safe fields | It would repeat the span, and is one setting away from logging card data (§8.1). |
| `Rejected` | Only a field in the error response, not a `PaymentStatus` | A third enum value | A rejected payment is never stored, so a stored payment can't have that status. The enum also feeds the OpenAPI document. |
| API documentation of the rules | Attributes on the request describe them; the validator enforces them | .NET's built-in validation from the same attributes | Its errors don't carry our error codes, and it can't check expiry against a `TimeProvider`. A test pins the documented limits. |
| Ids | UUIDv7 | UUIDv4 | Time-ordered, good for indexes and debugging. |
| Wrong-typed fields | 422 Rejected | 400 | "Must be an integer" is a validation rule in the brief, and Checkout validates data types too. |
| Performance tests | k6, also used as the demo traffic generator | Separate shell script, NBomber, JMeter | One tool for both jobs, runs from a container, thresholds live in the script. |
| CI jobs | Four: lint, build and test, security, container | A job for each check | Separate jobs would each rebuild the code or the image, and the published image wouldn't be the one that was tested. Also uses fewer metered minutes. |
| Security testing | Automated ZAP scan in CI | Manual pen test, no scan | Repeatable on every PR. A real pen test needs a deployed system and a specialist. |
| Coverage | 100% line and branch, enforced in CI | Report only | Objective and provable with one command. |
| C# linting | SDK analyzers (`latest-recommended`) + a few style rules | `latest-all`, Meziantou, SonarAnalyzer, StyleCop | Tried on this code: `latest-all` and Meziantou reported mostly library rules such as `ConfigureAwait`, and no bugs. Sonar works best with a server, and StyleCop is mostly about style, which `.editorconfig` covers. |
| NuGet audit warnings | Reported, but not build errors | Errors like every other warning | Advisories are published at any time, so a clean clone could stop building with no code change. The CI security job fails on them instead. |
| Idempotency window | 72h, 2xx-only caching | 24h | Matches Checkout's documented behaviour. |
| CVV in the idempotency fingerprint | Left out | Include it; HMAC with a key generated at startup | Even a hash of the CVV shouldn't be kept after authorisation. An HMAC key in the same memory wouldn't protect it. |

---

## 13. Known limitations and why

Each limitation is a deliberate choice. The README repeats this table for assessors.

| Limitation | Why | What production would do |
|---|---|---|
| In-memory payments and idempotency stores; data is lost on restart and not shared across instances | The brief explicitly allows it; a database adds setup cost for reviewers | Postgres + Redis behind the existing interfaces |
| No merchant authentication | Not in the brief; it would change the API reviewers test against | Per-merchant API keys or OAuth2; scope reads and idempotency keys per merchant |
| An unknown bank outcome (504), or an unexpected exception after the bank call (500), can't be resolved and releases the idempotency key, so a retry could charge twice | The simulator has no status query or bank-side idempotency. Keeping the key would lock the merchant out of a payment that may not have happened | `Pending` status stored before the bank call + reconciliation with the acquirer |
| The circuit breaker doesn't open if the bank sends headers and then stalls. Each payment waits for the full `HttpClient.Timeout` (15s) and ends as a 504 | The resilience handler finishes once the headers arrive, so it counts the call as a success. Fixing it needs a custom handler, for a failure the simulator never produces | Buffer the response body inside the resilience pipeline, so a stall counts as a failure |
| Only GBP, USD, EUR | The brief caps validation at 3 currencies | A currency table with per-currency minor-unit rules |
| No Luhn check | Not in the brief; it would reject the simulator's test cards | Add one alongside BIN/scheme detection |
| Idempotency fingerprint is a plain SHA-256 (not HMAC) | Held in memory only | HMAC with a managed secret once persisted |
| **CI: no CodeQL / Security-tab results** | The repo is private on a **free GitHub personal plan**, where code scanning needs paid GitHub Code Security | Enable CodeQL; scanner output already goes to the job summary meanwhile |
| **CI: required checks not enforced on `main`** | Branch protection isn't enforced for private repos on the **free plan** | Enforce required checks and reviews via rulesets |
| **CI: metered Actions minutes** | The **free plan** includes 2,000 private-repo minutes/month | Not a concern at this size (estimated 10-15 billed minutes per run); noted for transparency |
| No real penetration test; only an automated ZAP scan | It needs a deployed environment and an independent specialist | Pen test before launch, then at least yearly and after significant changes (PCI DSS requirement 11.4) |
| Performance figures aren't production capacity | Single instance, in-memory storage and a mock bank on one machine | Load, soak and stress tests in a production-like environment |
| No deployment (CD) | Out of scope for a take-home | Staging → canary gated on the §8.5 alerts → auto-rollback |
| Datadog not wired up | Reviewers can't run it without an account | Point OTLP at the Datadog Agent; recreate alerts as monitors (Terraform) |
