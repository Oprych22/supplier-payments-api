# Supplier payments API

What happens when two hundred people press "approve" at once, on three servers, and only half the payments fit under the
account's limit? This service lets through exactly the ones that fit, and no more. It is a small C#/.NET 10 API with
two-person approval, and most of the work went into proving that rule under load, retries and crashes.

**Contents:** how to run it, the API, decisions and risks, what's not built, what I'd do next; then how it was built
with AI agents, how I checked their output, and what the measurements showed.

## How to run it

Needs Docker (about 2.5 GB of RAM for SQL Server; on Apple Silicon it runs under emulation) and the .NET 10 SDK.
`dotnet test` starts a second SQL Server for the integration tests, so allow about 5 GB with the stack still up,
or point `IT_DB` at the compose database (below).

```bash
scripts/new-env.sh                      # writes .env: random SA password and JWT key (never committed)
docker compose up -d --build            # SQL Server, migrator + dev seed, 3 API replicas, nginx on 127.0.0.1:8190
curl 127.0.0.1:8190/health/ready

# tokens for the seeded users (Acme: alice enters, bob approves)
export $(grep JWT_SIGNING_KEY .env)
ALICE=$(dotnet run --project tools/Payments.Tokens -- --user a0000000-0000-0000-0000-0000000000a1 --company a0000000-0000-0000-0000-000000000001 --role payments:enter)
BOB=$(dotnet run --project tools/Payments.Tokens -- --user a0000000-0000-0000-0000-0000000000b1 --company a0000000-0000-0000-0000-000000000001 --role payments:approve)

curl -s 127.0.0.1:8190/payments -H "Authorization: Bearer $ALICE" -H "Idempotency-Key: inv-1001" \
  -H "Content-Type: application/json" \
  -d '{"accountId":"a0000000-0000-0000-0000-0000000000ac","amount":125.50,"supplierName":"Paper Co","supplierBankRef":"GB00TEST0001","reference":"INV-1001"}'
curl -s -X POST 127.0.0.1:8190/payments/<id>/approve -H "Authorization: Bearer $BOB"
```

Tests and evals are separate commands:

```bash
dotnet test                                                  # unit (offline) + integration (starts its own SQL Server)
dotnet test tests/Payments.UnitTests                         # unit only, no Docker
scripts/eval.sh --runs 3 --note "what changed"               # black-box evals against the running stack
scripts/eval.sh --runs 3 --holdout                           # adds the held-out cases
```

The integration tests start one SQL Server container per run with Testcontainers (same image as compose).
Testcontainers' reaper (Ryuk) removes it when the run ends; the tests don't stop it themselves, so with Ryuk
disabled it stays until removed by hand. Set `IT_DB` to use an existing server instead, e.g. the compose database:

```bash
IT_DB="Server=127.0.0.1,14331;User Id=sa;Password=<MSSQL_SA_PASSWORD from .env>;TrustServerCertificate=True" dotnet test
```

The evals stop and start containers (C14 kills an API replica, C15 stops SQL Server) and restore them afterwards.
Each run writes `evals/results/<runId>.json` (with service and eval versions) and one row per run in
`EXPERIMENTS.md`. Every HTTP call is traced to `evals/traces/` (gitignored); a sample is in `evals/trace-sample.jsonl`.

## The product

ASP.NET Core minimal API on .NET 10, EF Core + SQL Server 2022, 3 replicas behind nginx (docker compose).

| Endpoint | Who | Rules |
|---|---|---|
| `POST /payments` | role `payments:enter` | `Idempotency-Key` header required. Same key and same body → the original (200); same key, different body → 422. Amount > 0, at most 2 dp, not above the account's daily limit (422). The account must be the caller's company (404) |
| `GET /payments/{id}`, `GET /payments?status=&page=&pageSize=` | any user of the company | Company-scoped (404 otherwise), paged |
| `POST /payments/{id}/approve` | role `payments:approve` | A different user from the creator (403 `self_approval`). Releases at once if it fits today's limit, otherwise 409 `limit_exceeded` with `headroom` and the payment stays awaiting approval. 409 `already_released` for someone else's release; 200 if you already released it |
| `GET /accounts/{id}` | any user of the company | Today's spend and headroom in the account's local day |
| `/health/live`, `/health/ready` | none | Ready checks the database |

Every error is RFC 7807 ProblemDetails with a `code` and the `traceId`. Money is shown with exactly 2 decimal places
(stored as `decimal(19,4)`). Payment amounts are validated to 2 dp on the way in; account daily limits are seed data
and are assumed, not checked, to be 2 dp. A dropped or unavailable database returns 503
`database_unavailable` with `Retry-After`.

**The rule, precisely.** Each account has a daily limit, and the day is the account's local date (IANA time zone, so
DST days are 23 or 25 hours long). Spend counts at release. A payment is released only if one SQL statement can add it
to that account-day's total without passing the limit, and the claim, the spend and an audit event commit together.

**Where things are.** `src/Payments.Api` (endpoints, approve, EF model and migrations), `tools/Payments.Tokens` (dev
token CLI), `tests/` (unit, integration), `evals/Payments.Evals` (black-box runner, cases, results), `explore/`
(pre-design exploration), `deploy/nginx.conf`.

## Risks and mitigations

| Risk | Mitigation here | Residual |
|---|---|---|
| Overspend under concurrent approvals across servers | One conditional `UPDATE ... WHERE Spent + @amount <= (SELECT DailyLimit ...)` per account-day row; integration test on the SQL text; evals C1 C2 C4 H1 | One busy account queues on one row: fine for hundreds, not thousands per second |
| Double release | Claim `UPDATE ... WHERE Status = 'AwaitingApproval'` first, same transaction; DB CHECK constraints | none seen in C7, H1, H3 (3 runs each) |
| Self-approval / cross-company access | Identity only from the JWT; company-scoped queries (404); approver ≠ creator in code and as a DB CHECK; unknown users rejected (403) | Dev token issuer with a shared HS256 key stands in for a real identity provider |
| Retries (client, nginx) re-running a request | `Idempotency-Key` required on create (unique per company); same approver re-approving gets 200 | Keys are per company, not per user, and case-insensitive (collation) |
| Database outage | Dropped connections, timeouts and pool exhaustion map to 503 + `Retry-After`; no 500s in C15 | No server-side retry (not needed by the evidence, see "What's not built") |
| A replica dies mid-burst | nginx fails over on connect errors/timeouts, including POSTs (safe because of the above) | A request can run twice; idempotency carries it. No active health checks in nginx |
| Timeouts stack (connect 3 s + command 4 s can exceed nginx's 5 s) | Money-safe because every retry path is idempotent | No per-request deadline (documented, not built) |
| Midnight / DST | The day is the account's local date via `TimeZoneInfo`; unit tests for 23 h and 25 h days | Replica clock skew near local midnight relies on NTP |

## What's not built, and why

- **Server-side retry (EF execution strategy).** C15 passes without it once errors are honest 503s, so the evidence
  shows nothing to fix. It comes back if either of the first two alerts under "Metrics" fires.
- **A per-request deadline.** No timeout was seen in 3 runs. Its trigger is the second alert under "Metrics".
- **Bulk release, cancel/reject, changing a limit, company/user/account admin APIs.** These are out of scope for
  this version. Approval releases the payment. A payment over the account's whole limit is refused at
  create, and that rule needs revisiting if limits become editable.
- **A real identity provider, secrets manager, HA database, backups.** This is a demonstration project. The API and migrator
  connect as `sa` from a `.env`, and in production that would be a least-privilege login from a secrets store.
- **Eval cases cut for time:** a refused payment later approved (C16), and a mixed create-and-approve burst (H2,
  which overlaps existing cases).

## What I'd do next

In order, if this were going to production:

1. **An outbox for released payments.** Release is a status change today; nothing hands the payment to a bank. I'd
   write an outbox row in the same transaction as the release and have a worker submit it to the payment rail, with
   its own idempotency key and status (submitted, settled, failed).
2. **Reject and cancel**, plus an expiry for payments left awaiting approval (a payment refused for the limit stays
   awaiting approval and can be approved on a later day).
3. **Bulk release**: approve a list of payments in one request, each in its own transaction with a per-payment
   result, so clearing a long queue is one call. The single-payment path already handles the concurrency.
4. **Roles and user status read from the database** rather than only from the token, so removing a role or a user
   takes effect at once; check the user exists on read endpoints too (create and approve already do).
5. **A real identity provider and secrets store** in place of the dev HS256 issuer and `sa` from `.env`.
6. **Small clean-ups:** share the "user exists" check between create and approve; drop the field `ApprovalService`
   keeps only for logging; replace the exception-message matching in `DatabaseExceptionMapper` with error numbers
   where SqlClient provides them.

## The short story

1. **I looked before I built.** An exploration script (`explore/`) fired 200 concurrent approvals at SQL Server. The
   obvious "read today's total, check, insert" overspent in 3 of 3 runs (paid 1020 / 1370 / 1180 against a limit
   of 1000). Making it SERIALIZABLE didn't fix it: it deadlocked 198 of 200 and paid 20. One conditional `UPDATE`
   was exact in 3 of 3 runs. My assumption about SERIALIZABLE was wrong, and the findings doc says so.
2. **I measured first.** I built the thinnest correct path plus a black-box eval runner. The runner fires real HTTP
   at 3 API replicas behind nginx and grades each case against a known-correct answer. The baseline passed 3 of 8
   cases in every run. **Money was never wrong**: spend stayed at or below the limit in every case and run. But
   approvals failed with 500s.
3. **Every change after that was a measured step** with before and after counts, 3 runs each (`EXPERIMENTS.md`):

| Step | Version | Tuning cases passed, run 1 / 2 / 3 | What it fixed (evidence) |
|---|---|---|---|
| Baseline | 0.1.0 | 3/8, 3/8, 3/8 | 842 primary-key violations: first approvals of a day raced to create the day's spend row |
| Locked upsert for the day row | 0.2.0 | 7/8, 7/8, 7/8 | C1 C2 C4 C7 went from 0/3 to 3/3 |
| A dropped DB connection is transient (503) | 0.3.0 | 8/8, 8/8, 8/8 | C15: one 500 per run became 0 |
| Harder trap cases H1, H3 added | 0.3.0 | H1, H3 3/3 | Found nothing (graders later tightened, see below) |
| nginx failover | 0.4.0 | 9/10 ×3 | C14: requests stuck 40 s on a killed replica went from 3/0/1 to 0/0/0. **But** C15's honest 503s became 502s (46/46/34) |
| 3 s DB connect + 4 s command timeout | 0.5.0 | 10/10, 10/10, 10/10 | C15 back to honest 503s (502s 0/0/0); C14 still 0 stalls. Kept by a rule agreed **before** the run |
| Final-review fixes: unknown users → 403, pool timeout → 503, outcome logs, limit test | 0.6.0 | 10/10, 10/10, 10/10 | Found by the whole-branch review, not the evals |
| **Held-out cases (3, never seen while tuning)** | 0.5.0, 0.6.0, 0.6.1 | **3/3 in all 9 runs** | First run at 0.5.0, once tuning passed 10/10; run again after each later change. They never failed, so no change was made in response to them |
| Fresh-clone check: money shown at 2 dp; integration tests start their own SQL Server (Testcontainers) | 0.6.1 | 10/10 + held-out 3/3, ×3 | Found reading the API output and the README from a fresh clone, not by the evals |

## How I built this

- **Design, then plan, then build.** The design and plan were agreed before any product code, with every decision
  logged: who made it and on what evidence.
- **AI agents wrote the code to the plan.** I used Claude Code. A fresh agent built each task from the plan, and a
  separate agent reviewed every group of 2-3 tasks against the plan and the design. Every fix was re-reviewed.
  Reviewers never saw the held-out eval cases.
- **Every choice was mine.** The agents raised options; I decided.
- **Measured with evals.** Unit tests (offline) and integration tests (real SQL Server) prove the parts. The eval
  runner proves the whole system under concurrency and failure.

### How I checked the AI's output

- Independent review agents per batch of tasks, briefed with the plan, not with the builder's report. Reviews found
  real defects, for example:
  - a bare 500 without ProblemDetails
  - an ambiguous idempotency hash
  - eval graders that could pass without the fault ever happening
- Tests had to be seen failing before the fix (each task report recorded its red run).
- I re-checked claims that looked too good:
  - An agent said a response header was missing; `curl` showed it was there.
  - A suspiciously fast agent run was checked against the actual commit and results file.
- Numbers come only from result files and logs, and every odd number was explained before moving on. For example,
  C14's wall time of 6 s against 43-57 s was traced to 40 s client timeouts.

## Where I overruled the AI

- **Scope against the clock.** Two independent reviews said the scope was too big for the time and proposed
  a cut list (drop the chaos cases, thin the telemetry). I declined to cut anything and asked for timed checkpoints
  instead. Everything on the list was built and measured.
- **More review before building.** After the AI had a design ready for approval, I asked for an independent agent
  review and then a review in a fresh session. Those found real defects before any code existed: the eval
  could fail at local midnight, the database-pause test could never fail, and an expired-token test would pass
  falsely. Other gaps were a missing same-company rule and missing database constraints.
- **Keeping a known bug for the evals to find.** A reviewer flagged the first-of-day race in the approve path as
  Important. I had decided in the design that the builder would write it the natural way, so the eval would test it
  for real. It stayed in the baseline, and the eval found it: 842 primary-key violations.
- **Deciding by a rule, not a hunch.** When nginx failover helped one case and hurt another, I wasn't sure. So we
  agreed the keep-or-revert rule before running the experiment, and the numbers decided.
- **Tests weren't weakened to pass.** When a tightened test failed, the agent offered to relax it. The code was
  changed instead: approve stopped reading the limit outside the guarded statement.

## What the evals found that wasn't the code

- **My own assumption.** I expected SERIALIZABLE to be "safe with some deadlocks". It refused 98% of valid payments
  (explore/FINDINGS.md).
- **The plan.** One expected daylight-saving answer I wrote into the plan was wrong (London, 25 Oct 2026, 23:30Z is
  still the 25th). The builder's test caught it.
- **The graders.** Reviews of the eval runner found:
  - The chaos cases could pass without the fault ever hitting a request.
  - The database-restart case didn't require recovery.
  - Two harder cases accepted wrong status codes and never raced first approvals across replicas.

  Each grader was tightened before its numbers were used. Where a result was measured with a loose grader, the log
  says so.
- **The grader being too strict.** After nginx failover, C14 "failed" because clients no longer saw the fault. The
  grader now proves server-side that the killed replica was serving traffic.
- **The runner, not the service.** C14's wall time jumped between 6 s and 57 s. The trace showed requests stuck for
  exactly 40 s, which is the eval client's own timeout on a dead connection. That became the evidence for the nginx
  change.
- **Infrastructure interplay.** nginx's 5 s timeout, combined with the app's default 15 s database connect timeout,
  turned honest 503s into 502s. That is configuration, not code.

## Metrics

**Offline (before deploy):** unit tests and integration tests against a real SQL Server (`dotnet test`),
and the eval runner's counts per case per run. **Online (in production):** OpenTelemetry metrics
`payments.created`, `payments.released`, `payments.approval_refused{reason}`, `payments.approve.duration`;
traces through ASP.NET Core and SQL; JSON logs with trace ids, one structured log per approve outcome (no amounts
or bank details). Alert triggers I'd set:

- approve 503 rate > 1% over 5 minutes, or clients reporting retries that don't settle (would bring back server-side retry)
- any nginx `upstream timed out` or 502 on approve (would bring back a per-request deadline)
- `payments.approval_refused{reason="limit_exceeded"}` rising near end of day (finance may need a limit review)
- approve p95 above 2 s (one account's row is becoming a hotspot)

## Final state

Unit tests 48/48, integration tests 9/9 (no setup beyond Docker), build 0 warnings. Evals: 10/10 tuning
and 3/3 held-out in each of 3 runs (`evals/results/20261121-224538.json`).

## Licence

MIT, see `LICENSE`.
