# Read this first

Ten files carry this project. Read them in this order and you can explain the whole design
in an interview without memorising anything. For each one: **why it exists** and **what
breaks if you delete it**.

| # | File | Why it exists | What breaks without it |
|---|------|---------------|------------------------|
| 1 | [`docs/requirements.md`](requirements.md) | Fixes the scope: what ships, what is banned on purpose, and every user story with testable acceptance criteria | Scope drifts, features get added that the six-day budget cannot carry, and "done" becomes an opinion |
| 2 | [`docs/architecture.md`](architecture.md) | Layers, request flow, the full ERD with indexes, and every decision **with its cost** | The next developer re-litigates settled questions (why no Redis, why two providers) and the data model lives only in someone's head |
| 3 | [`docs/api-contract.md`](api-contract.md) | Every endpoint, request, response, error code and front-end note | The Angular client cannot start, and the back end and client drift until integration day |
| 4 | [`src/FreshCart.Api/Program.cs`](https://github.com/a7medmano/FreshCartAPI/blob/main/src/FreshCart.Api/Program.cs) | The composition root: DI, middleware order, endpoint map | The pipeline order silently changes (auth after authorization, errors without correlation ids) and nothing fails loudly |
| 5 | [`src/FreshCart.Infrastructure/Persistence/DatabaseProviders.cs`](https://github.com/a7medmano/FreshCartAPI/blob/main/src/FreshCart.Infrastructure/Persistence/DatabaseProviders.cs) | The single place that decides SQL Server vs PostgreSQL | Provider-specific code leaks into the model, and the hosted demo stops matching development |
| 6 | [`src/FreshCart.Infrastructure/Persistence/AppDbContext.cs`](https://github.com/a7medmano/FreshCartAPI/blob/main/src/FreshCart.Infrastructure/Persistence/AppDbContext.cs) | The persistence boundary: configurations by convention, one context | Entity configuration sprawls into `Program.cs`; migrations lose their anchor |
| 7 | [`Common/ProblemCodes.cs`](https://github.com/a7medmano/FreshCartAPI/blob/main/src/FreshCart.Api/Common/ProblemCodes.cs) | The error vocabulary the client branches on (RFC 7807 `code`) | The client starts matching English text, and error handling breaks the first time a message is reworded |
| 8 | [`Common/CorrelationIdMiddleware.cs`](https://github.com/a7medmano/FreshCartAPI/blob/main/src/FreshCart.Api/Common/CorrelationIdMiddleware.cs) | One id that ties a user's screenshot to a log line and to `problemDetails.traceId` | Debugging a production bug becomes guesswork, and support cannot connect a report to a request |
| 9 | [`tests/FreshCart.Tests/ApiFactory.cs`](https://github.com/a7medmano/FreshCartAPI/blob/main/tests/FreshCart.Tests/ApiFactory.cs) | Boots the real HTTP pipeline in memory with test configuration | Every test invents its own host, configuration diverges from production, and tests stop proving the real pipeline |
| 10 | [`docker-compose.yml`](https://github.com/a7medmano/FreshCartAPI/blob/main/docker-compose.yml) + [`Dockerfile`](https://github.com/a7medmano/FreshCartAPI/blob/main/Dockerfile) | The environment anyone can reproduce in three commands | "Works on my machine" returns, and the reviewer never sees the app running |

## How to read the repository in 30 minutes

1. `README.md` — what it is, three commands to run it (5 min).
2. `docs/requirements.md` §5–§6 — the scope and the stories (5 min).
3. `docs/api-contract.md` §1–§4 and one endpoint — the conventions (10 min).
4. `docs/architecture.md` §3–§5 and §7 (decisions) — the shape and the reasoning (7 min).
5. `src/FreshCart.Api/Program.cs` — see the pipeline in code (3 min).

## Six things an interviewer will ask (and the answers, from this repo)

1. **"Why does a paid order become Refunded instead of Cancelled?"** Because money moved.
   The state machine in `OrderStatusMachine` has no `Paid → Cancelled` edge, so `Order.Cancel`
   routes a paid order to `Refunded` and an unpaid one to `Cancelled`. A unit test caught the
   first version getting this wrong — the test is
   `Cancelling_a_paid_order_refunds_it`.
2. **"Why isn't the concurrency token a `rowversion`?"** Because `rowversion` is SQL Server
   only and `xmin` is PostgreSQL only, and this model has to run on both (architecture D7).
   The cost is that a manual `UPDATE` outside EF will not bump the version.
3. **"How do two databases not drift?"** One model, one set of configurations, two migration
   assemblies, and `DatabaseProviders` is the only file that knows which one is live.
4. **"Where does money get computed?"** `Order.Create` computes subtotal, shipping and total
   once and freezes `OrderItem.UnitPrice`; the API never recomputes a total from a request.
5. **"What stops a double order?"** A client-generated `Idempotency-Key`, a filtered unique
   index per user, and a replay that returns the original order.
6. **"What is the most common way role authorization breaks in ASP.NET Core?"** Claim mapping.
   `JwtSecurityTokenHandler` rewrites `role` to
   `http://schemas.microsoft.com/ws/2008/06/identity/claims/role` by default, so
   `RequireRole("Admin")` matches nothing and every admin request gets `403` with a perfectly
   valid token. This repo sets `MapInboundClaims = false` (architecture D16). The reason it is
   worth a whole question: the bug is invisible to negative tests. "A customer gets 403" passes
   for the wrong reason, and only a test that an **admin succeeds** catches it. Two tests pin it
   here — `AdminAuthorizationTests` and
   `Every_admin_endpoint_accepts_an_admin_and_rejects_a_customer`.

## It is deployed

Live: <https://freshcartapi.tryasp.net> · OpenAPI: <https://freshcartapi.tryasp.net/openapi/v1.json>.
The app is .NET 11 on IIS at MonsterASP (free plan, deployed from `main` by Git deploy), and the
database is Neon Postgres on its free plan. The deployment step is what turns the two claims this
repo makes — "runs on a clean machine" and "the tests prove it" — into something a reviewer can
open in a browser. The sandbox payment flow and the seeded admin are documented in the README.
The CI workflow that backs the "green on every push" claim runs on every push to `main`:
<https://github.com/a7medmano/FreshCartAPI/actions/workflows/ci.yml>.

## State of the build (end of Phase 6)

```
dotnet build FreshCart.sln -c Release                                  →  Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test  FreshCart.sln -c Release                                  →  Passed: 37, Skipped: 14
TEST_DATABASE_CONNECTION=... dotnet test FreshCart.sln -c Release      →  Passed: 51, Failed: 0, Skipped: 0
dotnet format FreshCart.sln --verify-no-changes                        →  no changes (the CI gate)
```

Both commands run on a clean checkout with the .NET 11 SDK. The unit suite needs no database:
the HTTP pipeline (health, correlation id, OpenAPI), the slug generator, the domain rules (order
state machine, stock, cart), the model configuration on both providers, the auth primitives
(JWT claims, refresh-token hashing, password hashing) and the claim contract the authorization
policies depend on. The integration suite builds a throwaway PostgreSQL database from the real
migrations and drives the real pipeline; without `TEST_DATABASE_CONNECTION` it reports as
skipped, never as passed.

## The one sentence that explains the project

> One deployable ASP.NET Core API with four inward-pointing layers, a frozen HTTP contract,
> SQL Server for development and PostgreSQL for the hosted demo, and a written cost next to
> every decision.
