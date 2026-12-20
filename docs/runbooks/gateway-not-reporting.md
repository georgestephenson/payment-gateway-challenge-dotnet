# GatewayNotReporting

**Severity:** critical. **Fires when** no metrics have arrived from any gateway instance for 3 to 4 minutes.

## What it means
Either the gateway is down, or it is running but its telemetry isn't reaching us. The other alerts can't fire in either case, because they treat missing data as no traffic.

## Impact
If the gateway is down, merchants can't take any payments. If only telemetry is lost, payments still work, but we would miss any other problem.

## First checks
1. Does the gateway answer? `curl -i http://localhost:5067/health/ready`
2. **No answer:** is the container running, and why did it stop? `docker compose ps -a api`, then `docker compose logs api --tail 100`.
3. **It answers:** telemetry is the problem. Check `OTEL_EXPORTER_OTLP_ENDPOINT`, and that the collector (the `lgtm` container) is running and reachable.
4. Did we deploy or change the configuration just before it started?

## What to do
- **It started with a deployment:** roll back.
- **The gateway crashed:** save its logs, then restart it. Stored payments and idempotency keys are lost, because they are only in memory (see [known limitations](../design.md#13-known-limitations-and-why)). Warn merchants that a retry could charge a customer twice.
- **Only telemetry is lost:** fix the connection. Until then, watch the gateway's own console logs.
