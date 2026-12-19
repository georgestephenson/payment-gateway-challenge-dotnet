# AI usage

How AI was used to build this project, and how its output was checked. Updated as each phase lands.

| Phase | What AI did (Claude Code) | What the human decided | Problems caught by checks |
|---|---|---|---|
| Planning | Researched Checkout's public API conventions; drafted the design, plan and `AGENTS.md` | Priorities and scope, Minimal APIs, following Checkout's style where the brief is silent, 100% coverage, no AI reviewer in CI | Prototypes showed .NET accepting `"100"` as a number, silent duplicate JSON fields, and idempotency keys that would never have been evicted |
| 1. Foundations | Wrote the build setup, health checks, tests and coverage script | Reviewed the PR. Approved fixing both review findings before merging, and plain `dotnet build` as the standard build command | Adding untested code on purpose showed the coverage gate passing when it should fail, because lambdas were invisible to it. Fixed before commit. An AI code review of the PR, checked by running the app, found that HTTPS redirection did nothing in production (the test supplied the missing port itself) and that a new NuGet advisory would have broken restore. Both fixed in the PR. |
| 2. CI skeleton | Wrote the CI workflow | Reviewed the PR | Breaking the code on purpose in a scratch clone confirmed that the format, build, test and coverage checks each fail when they should. |
| 3. Validation | Wrote the tests, then the domain types and validator | PR review (pending) | While writing the tests: a record prints every property, so a logged request would have leaked the card number and CVV. `ToString()` is now overridden and tested. |
| 4. Bank client | Wrote the tests, then the client and its resilience settings | PR review (pending) | Mapping each failure showed that the design would have answered "no payment was made" for a dropped connection, when the card might have been charged. Those cases are now "outcome unknown". Removing the no-retry, timeout and redirect settings one at a time confirmed that a test fails for each. |
| Linting | Compared the options on our code, then added the rules, script and CI job | Asked for linting in CI as its own PR; PR review (pending) | Breaking each rule on purpose showed that two of the planned style rules did nothing useful, so they were dropped. |
