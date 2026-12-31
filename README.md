# FreshCart API

An e-commerce REST API built with ASP.NET Core, EF Core, JWT authentication, xUnit tests and
Docker. It is the rebuilt back end of **FreshCart** — a small Angular shop whose original API
was a set of controllers talking straight to the database, with no contract, no tests and no
deployment story.

This is the version you can hand to a front-end developer, run on a clean machine, and read
in an afternoon.

> **Status:** Phase 6, complete. Every feature in the contract is built and tested, the pipeline is
> green on every push, and the API runs live (see below). The contract is frozen; the build order
> that got here is in [`docs/architecture.md`](docs/architecture.md) §11.

## Live demo

| | |
|---|---|
| **API** | <https://freshcartapi.tryasp.net> |
| **API reference (Scalar)** | <https://freshcartapi.tryasp.net/scalar/v1> |
| **OpenAPI document** | <https://freshcartapi.tryasp.net/openapi/v1.json> |
| **Health** | `/health/live` (process) and `/health/ready` (database) |
| **Database** | Neon Postgres, free plan, Frankfurt/London — separate from any other project |
| **Hosting** | MonsterASP.NET, free plan, .NET 11 on IIS, deployed from `main` by Git deploy |

The demo runs on a **sandbox** payment gateway: `POST /api/v1/payments/{orderId}/intent` then
`POST /api/v1/payments/{paymentId}/confirm` with an `X-Sandbox-Secret` header. No provider is
called and no card data is accepted or stored.

A seeded admin account exists on the demo database so a reviewer can try the admin routes
(`admin@freshcart.test`). Its password is deliberately **not** published here: an admin that
anyone on the internet can sign into is an admin that can deactivate every product in the demo.
Ask me for it, or run the API yourself with `Seed__AdminEmail` and `Seed__AdminPassword` set to
whatever you like.

Both the API and the database are on free plans: the first request after a quiet period may
take a moment while the database compute wakes up.

> **Demo-only setting:** the deployment runs with `Database:MigrateOnStartup=true` so the
> database builds itself on first boot. That is convenient for a demo and **wrong** for a
> database with real data: a bad migration would run unattended at startup. In production the
> migration is a deliberate step (`dotnet ef database update`) before the new version goes live.

---

## What the running API looks like

The reference at `/scalar/v1`, served by the live deployment, generated from the OpenAPI document
the API itself produces — every group below is a real endpoint set, not a mock-up:

![The API reference on the live deployment](docs/screenshots/api-reference.png)

`/health/ready` answering on the live deployment, which means the process is up *and* the
database answered:

![The readiness probe on the live deployment](docs/screenshots/health-ready.png)

## Continuous integration

Every push runs four jobs on GitHub Actions, and all four are green:

| Job | What it proves |
|-----|----------------|
| `build + test` | `dotnet format --verify-no-changes`, a warnings-as-errors build, then the unit suite and the integration suite against a real PostgreSQL service |
| `both migration sets match the model` | neither the SQL Server nor the PostgreSQL migration set has drifted from the EF Core model |
| `docker image builds` | the multi-stage Dockerfile builds |
| `docker compose up on a clean machine` | `.env.example` → `docker compose up` serves an API whose `/health/ready` answers, on a fresh runner |

Latest run: <https://github.com/a7medmano/FreshCartAPI/actions/workflows/ci.yml>

---

## The problem this repo solves

| Before | After |
|--------|-------|
| One Angular app + a controller layer that returned EF entities | A versioned REST contract (`docs/api-contract.md`) the client builds against |
| No data model anyone could defend | A documented ERD with indexes and transaction boundaries |
| No tests | Unit, integration and one end-to-end journey, green in CI |
| "Works on my machine" | `docker compose up` with a seeded database |
| Secrets in config files | Configuration through environment variables, `.env.example` only |
| Decisions made by accident | Every decision written down **with its cost** (`docs/architecture.md` §7) |

---

## Run it in three commands

```bash
git clone https://github.com/a7medmano/FreshCartAPI.git
cd FreshCartAPI
cp .env.example .env && docker compose up --build
```

Then:

| URL | What |
|-----|------|
| `http://localhost:5080/health/live` | liveness probe |
| `http://localhost:5080/health/ready` | readiness probe (database) |
| `http://localhost:5080/scalar/v1` | interactive API reference (Development) |
| `http://localhost:5080/openapi/v1.json` | OpenAPI document |

The API container waits for SQL Server, applies migrations and seeds demo data on first run.

**Without Docker** (needs the .NET 11 SDK and a SQL Server instance):

```bash
dotnet restore
dotnet build -c Release
dotnet test
dotnet run --project src/FreshCart.Api
```

---

## Endpoints

Full request/response shapes, error codes and front-end notes live in
[`docs/api-contract.md`](docs/api-contract.md). Summary:

| Area | Method & path | Auth |
|------|---------------|------|
| Auth | `POST /api/v1/auth/register` | public |
| Auth | `POST /api/v1/auth/login` | public |
| Auth | `POST /api/v1/auth/refresh` | public (refresh token in body) |
| Auth | `POST /api/v1/auth/logout` | public (refresh token in body) |
| Auth | `GET /api/v1/auth/me` | Bearer |
| Categories | `GET /api/v1/categories` · `GET /api/v1/categories/{id}` | public |
| Categories | `POST` · `PUT` · `DELETE /api/v1/categories/{id}` | Admin |
| Products | `GET /api/v1/products` (search, filter, sort, page) | public |
| Products | `GET /api/v1/products/{id}` · `GET /api/v1/products/slug/{slug}` | public |
| Products | `POST` · `PUT` · `DELETE /api/v1/products/{id}` | Admin |
| Products | `PATCH /api/v1/products/{id}/stock` | Admin |
| Cart | `GET /api/v1/cart` · `POST /api/v1/cart/items` | Bearer |
| Cart | `PUT` · `DELETE /api/v1/cart/items/{productId}` | Bearer |
| Cart | `DELETE /api/v1/cart` | Bearer |
| Orders | `POST /api/v1/orders` (checkout, idempotent) | Bearer |
| Orders | `GET /api/v1/orders` · `GET /api/v1/orders/{id}` | Bearer |
| Orders | `POST /api/v1/orders/{id}/cancel` | Bearer |
| Orders | `PATCH /api/v1/orders/{id}/status` | Admin |
| Payments | `POST /api/v1/payments/{orderId}/intent` | Bearer |
| Payments | `POST /api/v1/payments/{paymentId}/confirm` (sandbox) | Bearer + sandbox secret |
| Payments | `GET /api/v1/payments/{orderId}` | Bearer |
| System | `GET /health/live` · `GET /health/ready` · `GET /openapi/v1.json` | public |

---

## Configuration

Everything is read from configuration: `appsettings.json` → `appsettings.{Environment}.json`
→ environment variables. In containers, use the double-underscore form
(`ConnectionStrings__Default`). No secret is committed; `.env.example` lists every name.

| Variable | Default | Purpose |
|----------|---------|---------|
| `ASPNETCORE_ENVIRONMENT` | `Development` | selects `appsettings.{env}.json` |
| `ASPNETCORE_URLS` | `http://+:8080` | listen address inside the container |
| `Database__Provider` | `SqlServer` | `SqlServer` or `PostgreSql` |
| `ConnectionStrings__Default` | – | provider connection string |
| `Jwt__Issuer` | `FreshCart` | token issuer |
| `Jwt__Audience` | `FreshCartClient` | token audience |
| `Jwt__SigningKey` | – | HS256 key, **≥ 32 chars**, no default |
| `Jwt__AccessTokenMinutes` | `15` | access token lifetime |
| `Jwt__RefreshTokenDays` | `7` | refresh token lifetime |
| `Cors__AllowedOrigins__0` | `http://localhost:4200` | Angular dev origin |
| `Payment__SandboxSecret` | – | required by `POST /payments/{id}/confirm` |
| `Seed__Enabled` | `true` | seed demo catalogue on startup |
| `RateLimit__AuthPermitPerMinute` | `10` | auth requests per minute per IP |

---

## Repository structure

```
.
├── docs/
│   ├── requirements.md          scope, user stories, acceptance criteria, DoD
│   ├── architecture.md          layers, request flow, ERD, decisions and trade-offs
│   ├── api-contract.md          every endpoint, request, response, error code
│   ├── security-review.md       the threat model and what was checked against it
│   ├── read-first.md            the ten files that carry the design
│   └── screenshots/             the live API reference and a health probe, as they render
├── src/
│   ├── FreshCart.Domain/        entities, invariants, order state machine (no packages)
│   ├── FreshCart.Infrastructure/ EF Core, configurations, seeder, JWT, password hashing
│   ├── FreshCart.Migrations.SqlServer/   migrations for SQL Server
│   ├── FreshCart.Migrations.PostgreSql/  migrations for PostgreSQL
│   └── FreshCart.Api/           HTTP surface: endpoints, DTOs, middleware, Program.cs
├── tests/FreshCart.Tests/       unit suite and integration suite against a real database
├── .github/workflows/ci.yml     format, build, tests, migrations, image, compose — on every push
├── Dockerfile                   multi-stage, non-root runtime image
├── docker-compose.yml           api + SQL Server (PostgreSQL profile for the demo shape)
├── .env.example                 every setting, no secrets
└── FreshCart.sln
```

---

## Design in one paragraph

One deployable process, one relational database, four layers with dependencies pointing
inward: **Endpoints** (HTTP only) → **Application** (use cases, transactions) → **Domain**
(rules, no framework) → **Infrastructure** (EF Core, JWT, sandbox payments). SQL Server is the
development database because that is what the market asks for; the model is
provider-agnostic so the hosted demo runs on free PostgreSQL, with a migration set per
provider. No cache server, no broker, no microservices — every one of those would add
operational cost with nothing to show for it at this size. The reasoning, the alternatives
and the price of each choice are in [`docs/architecture.md`](docs/architecture.md) §7.

---

## Tests

```bash
dotnet test                                    # everything (integration tests skip without a database)
dotnet test --filter Category=Unit             # fast suite, no database
TEST_DATABASE_CONNECTION="Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=postgres" \
  dotnet test --filter Category=Integration    # builds a throwaway database from the migrations
```

Current state: **53 tests** — 39 unit tests that need nothing, and 14 integration tests that
build a throwaway PostgreSQL database from the real migrations and drive the real HTTP pipeline:
checkout idempotency, the race for the last unit, the sandbox payment lifecycle, stock returning
on cancel, cross-customer access returning `404`, refresh-token reuse detection (a replayed token
revokes the whole session chain) and session-wide logout,
one end-to-end journey from registration to a paid order, and an admin matrix that hits
**every** admin endpoint twice — once with an admin token (must succeed) and once with a
customer token (must be `403 forbidden`). Without
`TEST_DATABASE_CONNECTION` the integration tests report as skipped, never as passed.
Counts are published per phase in `docs/read-first.md`.

Schema:

```bash
# apply migrations and seed demo data (compose does this for you)
Database__MigrateOnStartup=true Seed__Enabled=true dotnet run --project src/FreshCart.Api

# add a migration, once per provider
dotnet ef migrations add <Name> --project src/FreshCart.Migrations.SqlServer \
  --startup-project src/FreshCart.Api -- --provider SqlServer
dotnet ef migrations add <Name> --project src/FreshCart.Migrations.PostgreSql \
  --startup-project src/FreshCart.Api -- --provider PostgreSql
```

---

## Roadmap

| Phase | Content | Status |
|-------|---------|--------|
| 1 | Docs, contract, skeleton, Docker, CI | ✅ |
| 2 | Domain model, migrations (both providers), seed | ✅ |
| 3 | Auth (JWT + refresh rotation) | ✅ |
| 4 | Catalog, cart, orders, payment sandbox | ✅ |
| 5 | Integration suite, security review, CI green | ✅ |
| 6 | Live deployment (PostgreSQL), screenshots, README | ✅ |

---

## Licence

MIT — see `LICENSE`. The domain and the name come from the author's earlier FreshCart
project; the code here is a rewrite.
