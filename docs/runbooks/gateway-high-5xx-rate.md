# GatewayHigh5xxRate

**Severity:** critical. **Fires when** more than 1% of `POST /api/payments` requests get a 5xx for 5 minutes.

## What it means
Either the bank is failing (502 and 504) or the gateway has a bug (500, and some 502s).

## Impact
Merchants can't complete some payments, and the 99.9% availability target is at risk.

## First checks
1. Is [AcquiringBankUnavailable](acquiring-bank-unavailable.md) firing as well? Then that is the cause: follow that runbook.
2. [Dashboard](http://localhost:3000/d/payment-gateway), "Requests per second": which status is it?
   - **500:** an unhandled exception in the gateway.
   - **502 with `rejected` on "Bank calls by outcome":** the bank refused our request as invalid. This is our bug.
   - **504:** the outcome is unknown, so follow [AcquiringBankUnavailable](acquiring-bank-unavailable.md).
3. Logs: `{service_name="payment-gateway"} | severity_number >= 17` shows errors only. Open the trace from one of them.
4. Did it start with a deployment?

## What to do
- **It started with a deployment:** roll back first, then investigate.
- **A merchant reports an error:** search for the `request_id` in their response. It is the trace id.
- **The bank refuses our requests:** compare what we send with the bank's specification. Never log the request to debug this, because it contains the card number and CVV.
