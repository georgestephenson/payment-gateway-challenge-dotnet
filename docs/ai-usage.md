# AI usage

How AI was used to build this project, and how its output was checked. Updated as each phase landed.

| Phase | What AI did (Claude Code) | What the human decided | Problems caught by checks |
|---|---|---|---|
| Planning | Researched Checkout's public API conventions; drafted the design, plan and `AGENTS.md` | Priorities and scope, Minimal APIs, following Checkout's style where the brief is silent, 100% coverage, no AI reviewer in CI | Prototypes showed .NET accepting `"100"` as a number, silent duplicate JSON fields, and idempotency keys that would never have been evicted |
| 1. Foundations | Wrote the build setup, health checks, tests and coverage script | Reviewed the PR. Approved fixing both review findings before merging, and plain `dotnet build` as the standard build command | Adding untested code on purpose showed the coverage gate passing when it should fail, because lambdas were invisible to it. Fixed before commit. An AI code review of the PR, checked by running the app, found that HTTPS redirection did nothing in production (the test supplied the missing port itself) and that a new NuGet advisory would have broken restore. Both fixed in the PR. |
| 2. CI skeleton | Wrote the CI workflow | Reviewed the PR | Breaking the code on purpose in a scratch clone confirmed that the format, build, test and coverage checks each fail when they should. |
| 3. Validation | Wrote the tests, then the domain types and validator | Reviewed the PR | While writing the tests: a record prints every property, so a logged request would have leaked the card number and CVV. `ToString()` is now overridden and tested. |
| 4. Bank client | Wrote the tests, then the client and its resilience settings | Reviewed the PR | Mapping each failure showed that the design would have answered "no payment was made" for a dropped connection, when the card might have been charged. Those cases are now "outcome unknown". Removing the no-retry, timeout and redirect settings one at a time confirmed that a test fails for each. An AI code review of the PR found three failures reported with the wrong outcome (unknown charset, redirect, connect timeout) and two kinds of bad base URL that startup accepted. All five were fixed with tests. A sixth finding, about stalled responses and the circuit breaker, is documented as a limitation (design §13). |
| Linting | Compared the options on our code, then added the rules, script and CI job | Asked for linting in CI as its own PR; reviewed the PR | Breaking each rule on purpose showed that two of the planned style rules did nothing useful, so they were dropped. |
| 5. Endpoints | Wrote the tests, then the endpoints, processor, storage and error handling | Reviewed the PR | A prototype showed that the design's way of returning 422 sent the wrong content type. Two AI-written tests were wrong, and one of them deadlocked; test runs now have a time limit. An AI code review of the PR found four problems with error responses: a property name that crashed the error handler, an unknown charset returned as a 500, and errors without `request_id` or HSTS. All four were fixed with tests. The review's suggested HSTS fix was tried and didn't work, so a different one was used. |
| 6. Idempotency | Wrote the tests, then the store and its use in the processor | Reviewed the PR | The design's concurrent dictionary plus a locked queue was replaced by one lock, which is easier to prove correct. A test with 100 parallel requests confirms that only one reaches the bank. An AI code review of the PR found that a key header sent twice counted as a new key, so a retry could charge again, and that the fingerprint included the CVV. Both were fixed with tests. The review's suggested HMAC wouldn't have helped, because its key would sit in the same memory, so the CVV is left out instead. A third finding, an exception after the bank call releasing the key, is documented as a limitation (design §13). |
| 7. Observability | Wrote the tests, then the logs, metrics, traces and OpenTelemetry setup | Reviewed the PR | Planting leaks on purpose showed that the test on exported telemetry missed a CVV, because the export format is binary. It now checks for that encoding too. An AI code review of the PR found that a card number in the URL was exported on the request span, that a caller could turn off tracing for their own payments, and that two tests shared a trace id and could fail at random. All three were fixed, and the first two have tests that failed before the fix. |
| 8. Documentation | Wrote the README | Reviewed the PR | The README's steps were followed in a clean clone, and every link was checked. |
| 9. Observability stack | Wrote the container image, dashboard, alerts, runbooks and k6 script | Reviewed the PR | Following an alert to its logs in a real browser showed that Grafana's link from a trace to its logs found nothing, although the log existed. The image searched only the few milliseconds the request lasted. Now fixed in our settings. An AI code review of the PR found that no alert fired if the gateway itself went down, that two runbooks could point to the wrong cause, and that Grafana and the API were open to the local network. All four were fixed. |
| 10. CI completion | Wrote the security, container and end-to-end steps, and the Dependabot settings | Reviewed the PR | The first ZAP scan passed, but the API's logs showed that all 694 payments it sent had been rejected as invalid, so it had tested almost nothing. It now sends valid payments, which revealed a missing security header, and it fails if no payment gets through. A problem was planted for each scanner to confirm that it fails. An AI code review of the PR found that ZAP still never reached the endpoint that retrieves a payment, that one valid payment was enough to pass the check on ZAP, that the secret scan passed when it couldn't read the git history, that the ZAP script used a Linux-only option, and that the docs overstated which findings fail the build. All five were fixed. |
| Final review | Checked the finished solution against the brief, ran it, and reviewed all the code | Asked for the review and chose what to fix | Running the full suite ten times showed that the test for leaked card data failed at random: it compared text by language rules, which ignore the control character it was looking for. Running in production mode behind a proxy showed an endless redirect that no document mentioned. Reading the OpenAPI document showed that it listed no required fields or limits. All three were fixed. A retry after a 504 charging twice was confirmed with a fake bank, and stays a documented limitation (design §13). |

## Measurements

As of the final review:

- **AI involvement:** every pull request. Claude Code wrote the code, tests and documentation.
- **Tests:** 300 unit and integration tests and 3 end-to-end tests, with 100% line and branch coverage.
- **How the problems above were found:**

| Found by | Problems |
|---|---|
| Prototyping a framework feature before relying on it | 4 |
| Breaking something on purpose to see if a check fails | 3 |
| Writing the tests or mapping out the failures first | 2 |
| Code review of the pull request | 27 |
| Using the finished feature, or reading its logs, instead of trusting a green result | 2 |
| Reviewing and running the finished solution as a whole | 3 |

Most were found by reviewing the pull requests or checking an assumption, not by the tests passing.
