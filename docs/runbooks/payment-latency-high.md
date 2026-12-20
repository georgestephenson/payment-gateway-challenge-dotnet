# PaymentLatencyHigh

**Severity:** warning. **Fires when** the p99 of `POST /api/payments` is over 1 second for 10 minutes, meaning 1 request in 100 is slower than that.

## What it means
Payments are slow. Most of the time is spent waiting for the bank, so it is usually the cause. This often comes before [AcquiringBankUnavailable](acquiring-bank-unavailable.md).

## Impact
Checkouts are slow. If the bank takes longer than 5 seconds we give up, and the merchant gets a 504 because the card may have been charged.

## First checks
1. [Dashboard](http://localhost:3000/d/payment-gateway), "Bank calls by outcome": are there any `unknown` or `unavailable` calls? If so, it is probably the bank timing out. If 1 call in 100 times out, that is enough to fire this alert.
2. Compare "Payment latency" with "Bank latency". If they rise together, it is the bank. If only ours rises and step 1 found nothing, it is the gateway. "Bank latency" leaves out failed calls, so it can't show timeouts.
3. Click a dot high up on "Payment latency" to open that trace, and see which step took the time.
4. If it is the gateway, check CPU, garbage collection and thread pool queue. In Explore, Prometheus, they start with `dotnet_`.
5. Did traffic go up, or did we deploy?

## What to do
- **The bank is slow:** contact the bank, and be ready for AcquiringBankUnavailable.
- **The gateway is slow after a deployment:** roll back.
- **Don't raise the bank timeout** to make the errors go away. Merchants would wait longer and requests would pile up.
