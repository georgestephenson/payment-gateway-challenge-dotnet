#!/usr/bin/env bash
# Lints the files the C# compiler doesn't see: shell scripts and GitHub workflows.
# C# is linted by 'dotnet build' and 'dotnet format'. Needs Docker.
set -euo pipefail
cd "$(dirname "$0")/.."

shellcheck=koalaman/shellcheck:v0.12.0@sha256:58f379f5dc85dd049c9795f66706745f7cf9c8638f5149f4a5b87c0d42de4149
actionlint=rhysd/actionlint:1.7.12@sha256:b1934ee5f1c509618f2508e6eb47ee0d3520686341fec936f3b79331f9315667
zizmor=ghcr.io/zizmorcore/zizmor:1.33.1@sha256:ecd3ffe6158de1322e05a044ed43749bee12b1dccb7e1a7859bc6ac4b2a1c516

lint() {
    docker run --rm --network none --volume "$PWD:/repo:ro" --workdir /repo "$@"
}

echo "Shell scripts (ShellCheck)"
lint "$shellcheck" tools/*.sh

echo "Workflow correctness (actionlint)"
lint "$actionlint"

echo "Workflow security (zizmor)"
lint "$zizmor" --offline --no-progress .github/workflows
