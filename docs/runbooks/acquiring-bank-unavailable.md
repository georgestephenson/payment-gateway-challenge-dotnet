# AcquiringBankUnavailable

**Severity:** critical. **Fires when** more than 5% of bank calls are unavailable or have an unknown outcome for 2 minutes.

## What it means
The acquiring bank is down, timing out or unreachable. When enough calls fail, the circuit breaker opens and we stop calling the bank for a few seconds at a time. Those payments count as unavailable too.

## Impact
Merchants can't take some or all payments. They get one of two answers:
- **502:** nothing was charged. It is safe to try again with the same `Idempotency-Key`.
- **504:** we don't know. **The card may have been charged.**

## First checks
1. [Dashboard](http://localhost:3000/d/payment-gateway), "Bank calls by outcome": is it `unavailable`, `unknown` or both? Unknown is worse, because money may have moved.
2. "Bank failures": what share of calls is failing? Don't judge this from "Circuit breaker". It opens when 10% of calls fail, so open doesn't mean a full outage. It also needs at least 100 calls in 40 seconds, so with little traffic it stays closed even if every call fails.
3. "Bank latency": a rise just before the failures points to the bank slowing down, so expect timeouts.
4. Logs: `{service_name="payment-gateway"} | severity_number >= 13`. Open a trace from one of them and look at the status or error on the bank call.
5. Did we deploy or change `BankSimulator__BaseUrl` or the network just before it started?

## What to do
- **The bank is down:** contact the bank and tell merchants. The circuit breaker tests the bank by itself and closes when it recovers, so nothing needs restarting.
- **We caused it:** roll back.
- **Don't add retries on the bank call.** It isn't idempotent, so a retry could charge a customer twice.
- **After any `unknown` outcomes:** find them with `{service_name="payment-gateway"} |= "outcome unknown"` and check each one with the bank. The gateway doesn't store these payments yet (see [known limitations](../design.md#13-known-limitations-and-why)).
