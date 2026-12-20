# Runbooks

One page per alert: what it means, who is affected, what to check first and what to do. The alerts are defined in [rules.yaml](../../observability/grafana/alerting/rules.yaml) and explained in [design section 8.5](../design.md#85-alerts).

| Alert | Severity | Fires when |
|---|---|---|
| [AcquiringBankUnavailable](acquiring-bank-unavailable.md) | Critical | More than 5% of bank calls fail for 2 minutes |
| [GatewayHigh5xxRate](gateway-high-5xx-rate.md) | Critical | More than 1% of payment requests get a server error for 5 minutes |
| [GatewayNotReporting](gateway-not-reporting.md) | Critical | No metrics arrive from the gateway for 3 to 4 minutes |
| [AuthorizationRateDrop](authorization-rate-drop.md) | Warning | Fewer than 60% of answered payments are authorised for 10 minutes |
| [PaymentLatencyHigh](payment-latency-high.md) | Warning | 1% of payment requests take over 1 second for 10 minutes |

**Links below** assume the local stack (`docker compose --profile observability up -d`). The dashboard is [Payment gateway](http://localhost:3000/d/payment-gateway), and log queries go in Grafana under Explore, Loki.

**Where the traces are:** click a dot on the "Payment latency" panel, or expand a log line and open its trace.
