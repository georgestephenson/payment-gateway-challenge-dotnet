#!/usr/bin/env bash
# Scans the running API for security problems with OWASP ZAP. Needs Docker, and the API and simulator running in compose:
# docker compose up -d --build --no-deps bank_simulator api
# Fails on any finding, however small. This is an automated scan, not a penetration test.
set -euo pipefail
cd "$(dirname "$0")/../.."

started=$(date --utc +%Y-%m-%dT%H:%M:%SZ)
docker compose run --rm zap

# If ZAP can't build a valid payment, every request is rejected and the scan passes without testing much.
payments=$(docker compose logs api --since "$started" | grep -c 'Payment processed' || true)
echo "Payments that got past validation: $payments"
if [[ $payments -eq 0 ]]; then
    echo 'The scan never got past validation. Check tools/zap/zap.properties.' >&2
    exit 1
fi
