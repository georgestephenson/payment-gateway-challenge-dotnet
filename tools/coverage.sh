#!/usr/bin/env bash
# Runs the unit and integration tests and fails below 100% line or branch coverage.
# End-to-end tests are left out because they need the bank simulator.
# What counts towards coverage is set in test/testconfig.json.
set -euo pipefail
cd "$(dirname "$0")/.."

output=artifacts/coverage
rm -rf "$output"

for project in test/*.UnitTests test/*.IntegrationTests; do
    [[ -d "$project" ]] || continue
    dotnet test --project "$project" --results-directory "$output/$(basename "$project")" --coverlet
done

dotnet tool restore
dotnet reportgenerator \
    "-reports:$output/*/*.xml" \
    "-targetdir:$output/report" \
    '-reporttypes:Html;TextSummary;MarkdownSummaryGithub' \
    minimumCoverageThresholds:lineCoverage=100 \
    minimumCoverageThresholds:branchCoverage=100

cat "$output/report/Summary.txt"
