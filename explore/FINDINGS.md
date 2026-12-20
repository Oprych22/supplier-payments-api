# Exploration findings (before design)

Script: `explore/explore.cs` (version `explore-0.1`). Results: `explore/results/explore-20261121T203623.json`.
Setup: SQL Server 2022 in Docker on one Linux host, 200 concurrent approval attempts, each on its own pooled
connection (to the database that looks the same as several app servers). Limit 1000, each payment 10, so the
**correct answer is exactly 100 released and 1000 spent**. 3 runs each; counts per run.

| Check | Run 1 | Run 2 | Run 3 | Verdict |
|---|---|---|---|---|
| A1 read total, check, insert (READ COMMITTED) | 102 released, paid 1020 | 137 released, paid 1370 | 118 released, paid 1180 | **Overspends every run** (as expected) |
| A2 one conditional `UPDATE ... WHERE Spent + @m <= limit` on a per-account-per-day row | 100 released, paid 1000 | 100, 1000 | 100, 1000 | **Exact every run** (as expected) |
| A3 read total, check, insert (SERIALIZABLE) | 2 released, 198 deadlocks | 2, 198 | 2, 198 | **Assumption wrong**: I expected "safe but some deadlocks". It is safe but refuses 98 payments that fit: paid 20 of 1000 |
| A5 same as A2, spread over 50 accounts | 200 released, 0 overspent | 200, 0 | 200, 0 | Correct |

An earlier run of the same script (console output only; the JSON write failed and was fixed) gave A1 108 / 156 / 117
released, A2 100 / 100 / 100, A3 2 / 2 / 2 released: the same picture.

Latency (ms, per attempt, from the JSON):

| Check | p50 per run | p95 per run | wall per run |
|---|---|---|---|
| A2 one hot account | 297 / 273 / 421 | 311 / 281 / 460 | 319 / 298 / 480 |
| A5 50 accounts | 20 / 51 / 14 | 42 / 129 / 24 | 80 / 157 / 71 |
| A3 serializable | 7713 / 3155 / 1759 | 7727 / 3176 / 1800 | 7745 / 3187 / 1818 |

A4 timezones (.NET 10 on Linux): IANA ids work, and so does the Windows id `Eastern Standard Time`. Local days are 23h and 25h
on the DST change days (New York 2026-03-08 and 2026-11-01, London 2026-03-29 and 2026-10-25), and Kolkata's +05:30
offset is handled. One minute before local midnight maps back to the right local day in every case.

## What this means for the design

1. The obvious first version (A1) breaks the main rule (never over the limit) under exactly the load this service is for. A test with
   one request at a time would never show it, so the evals must fire concurrent approvals.
2. Making it SERIALIZABLE (A3) is not a fix: it swaps overspending for refusing nearly everything. Retrying
   deadlocks would recover some of that at a latency cost; this run didn't measure that.
3. A single conditional UPDATE on a per-account-per-day spend row (A2) was exact in all 3 runs, with no retries.
4. Cost of A2: one hot account serialises on its row. 200 attempts took 0.3-0.5 s of wall time on one account,
   against 0.07-0.16 s spread over 50 accounts. This comparison is confounded: in A5 no account reached its limit. It
   is fine at "hundreds per account"; it would matter at thousands per second on one account.
5. The "day" must be the account's local date, computed in .NET (A4 works). DST days are 23 or 25 hours long, so a
   day can't be assumed to be 24h.

## Not checked here (assumptions still open)

- Creating the per-day spend row on the first approval of the day, when two approvals race to create it (insert race
  / primary key violation). The script pre-created the rows.
- Behaviour across real separate processes and hosts, and through EF Core rather than raw SQL.
- Microsoft.Data.SqlClient 6.1.1 pulls System.Security.Cryptography.Pkcs 9.0.4, which has known advisories
  (NU1902/NU1903 build warnings). Pin a patched version in the service.
- The container start time I'd assumed (20-40 s) was wrong: it was ready about 6 s after `docker run`.
