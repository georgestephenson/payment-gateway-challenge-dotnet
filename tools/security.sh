#!/usr/bin/env bash
# Looks for NuGet packages with known vulnerabilities, and for secrets anywhere in the git history. Needs Docker and jq.
set -euo pipefail
cd "$(dirname "$0")/.."

gitleaks=ghcr.io/gitleaks/gitleaks:v8.30.1@sha256:c00b6bd0aeb3071cbcb79009cb16a60dd9e0a7c60e2be9ab65d25e6bc8abbb7f

echo "Vulnerable packages (NuGet)"
# The command succeeds even when it finds something, so the result has to be checked.
report=$(dotnet package list --vulnerable --include-transitive --format json) || {
    echo "$report" >&2
    exit 1
}
found=$(jq -r '.projects[].frameworks[]? | (.topLevelPackages[]?, .transitivePackages[]?)
    | "\(.id) \(.resolvedVersion): \(.vulnerabilities[] | "\(.severity) \(.advisoryurl)")"' <<< "$report" | sort -u)
if [[ -n $found ]]; then
    echo "$found" >&2
    exit 1
fi
echo "None found"

echo "Secrets (gitleaks)"
docker run --rm --network none --volume "$PWD:/repo:ro" "$gitleaks" git /repo --redact --no-banner
