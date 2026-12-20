#!/usr/bin/env bash
# Scans the running API for security problems with OWASP ZAP. Needs Docker, curl and jq, and the API and simulator
# running in compose: docker compose up -d --build --no-deps bank_simulator api
# Fails on any finding of low risk or above. ZAP's script leaves out informational ones.
# This is an automated scan, not a penetration test.
set -euo pipefail
cd "$(dirname "$0")/../.."

fail() {
    echo "$1 Check tools/zap." >&2
    exit 1
}

log=$(mktemp)
trap 'rm -f "$log"' EXIT

# ZAP needs the id of a real payment. Its own placeholder isn't a GUID, so the routing would answer with a 404.
address=$(docker compose port api 8080)
PAYMENT_ID=$(curl --silent --show-error --fail "http://$address/api/payments" \
    --header 'Content-Type: application/json' --data '{
    "card_number": "2222405343248877", "expiry_month": 12, "expiry_year": 2035,
    "currency": "GBP", "amount": 1050, "cvv": "123"}' | jq --raw-output --exit-status .id)
export PAYMENT_ID

started=$(date -u +%Y-%m-%dT%H:%M:%SZ)
docker compose run --rm zap | tee "$log"

# The scan also passes if ZAP's requests never get far enough to test anything, so check that they did.
# A normal scan processes about 40 payments. With only a few, most were rejected as invalid or for reusing a key.
processed=$(docker compose logs api --since "$started" | grep -c 'Payment processed' || true)
echo "Payments that got past validation: $processed"
[[ $processed -ge 10 ]] || fail 'Too few payments got past validation.'
grep -Eq '^Payments retrieved by id: [1-9]' "$log" || fail 'ZAP never retrieved a payment.'
