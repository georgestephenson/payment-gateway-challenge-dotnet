# AuthorizationRateDrop

**Severity:** warning. **Fires when** fewer than 60% of the payments the bank answered are authorised for 10 minutes.

## What it means
The gateway and the bank are both answering, but the bank is declining more than usual. Nothing looks broken technically, which is why this alert exists.

## Impact
Merchants lose sales, and their customers see good cards declined.

## First checks
1. [Dashboard](http://localhost:3000/d/payment-gateway), "Payments by status": did declines go up, or did authorised payments go down? With very little traffic, a few declines are enough to fire this.
2. Is it one currency? In Explore, Prometheus:
   ```promql
   sum by (currency) (rate(payment_gateway_payments_processed_total{status="authorized"}[5m]))
   / sum by (currency) (rate(payment_gateway_payments_processed_total{status=~"authorized|declined"}[5m]))
   ```
3. Is [AcquiringBankUnavailable](acquiring-bank-unavailable.md) firing too? Then the bank is probably having a wider problem.
4. Did we deploy just before? A mistake in how we send the expiry date, amount or CVV can make a bank decline good cards.

## What to do
- **It started with a deployment:** roll back.
- **Otherwise:** ask the bank whether an issuer or card scheme has an incident.
- **Many small payments being declined quickly** can mean someone is testing stolen cards. Tell the fraud team. The gateway has no rate limiting or merchant accounts yet, so blocking has to happen in front of it.
- The 60% threshold is a starting point. Adjust it once there is real traffic to compare with.
