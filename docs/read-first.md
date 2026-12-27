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
| 5 | [`Infrastructure/Persistence/DatabaseProviders.cs`](https://github.com/a7medmano/FreshCartAPI/blob/main/src/FreshCart.Api/Infrastructure/Persistence/DatabaseProviders.cs) | The single place that decides SQL Server vs PostgreSQL | Provider-specific code leaks into the model, and the hosted demo stops matching development |
| 6 | [`Infrastructure/Persistence/AppDbContext.cs`](https://github.com/a7medmano/FreshCartAPI/blob/main/src/FreshCart.Api/Infrastructure/Persistence/AppDbContext.cs) | The persistence boundary: configurations by convention, one context | Entity configuration sprawls into `Program.cs`; migrations lose their anchor |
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

## State of the build (Phase 1)

```
dotnet build FreshCart.sln -c Release   →  Build succeeded. 0 Warning(s), 0 Error(s)
dotnet test  FreshCart.sln -c Release   →  Passed: 16, Failed: 0, Skipped: 0
```

Both commands run on a clean checkout with the .NET 10 SDK and no database: Phase 1 tests
exercise the HTTP pipeline (health, correlation id, OpenAPI) and the slug generator. The
database-backed suite arrives with the domain model in Phase 2.

## The one sentence that explains the project

> One deployable ASP.NET Core API with four inward-pointing layers, a frozen HTTP contract,
> SQL Server for development and PostgreSQL for the hosted demo, and a written cost next to
> every decision.
