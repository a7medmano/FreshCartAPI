# FreshCart API

An e-commerce REST API built with ASP.NET Core, EF Core, JWT authentication, xUnit tests and
Docker. It is the rebuilt back end of **FreshCart** — a small Angular shop whose original API
was a set of controllers talking straight to the database, with no contract, no tests and no
deployment story.

This is the version you can hand to a front-end developer, run on a clean machine, and read
in an afternoon.

> **Status:** Phase 1 — documentation, API contract and runnable skeleton.
> The contract is frozen; features land phase by phase (see [`docs/architecture.md`](docs/architecture.md) §11).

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

**Without Docker** (needs the .NET 10 SDK and a SQL Server instance):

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
│   ├── requirements.md      scope, user stories, acceptance criteria, DoD
│   ├── architecture.md      layers, request flow, ERD, decisions and trade-offs
│   ├── api-contract.md      every endpoint, request, response, error code
│   └── read-first.md        the ten files that carry the design
├── src/FreshCart.Api/
│   ├── Endpoints/           HTTP surface (route groups)
│   ├── Contracts/           request/response DTOs
│   ├── Application/         use cases
│   ├── Domain/              entities and rules
│   ├── Infrastructure/      EF Core, JWT, sandbox payment gateway
│   ├── Migrations/          one folder per database provider
│   └── Program.cs           composition root
├── tests/FreshCart.Tests/   unit and integration tests
├── .github/workflows/ci.yml build + test on every push
├── Dockerfile               multi-stage, non-root runtime image
├── docker-compose.yml       api + SQL Server (PostgreSQL profile for the demo shape)
├── .env.example             every setting, no secrets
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
dotnet test                                    # everything
dotnet test --filter Category=Unit             # fast suite, no Docker
dotnet test --filter Category=Integration      # endpoints against a real database
```

The suite is split so a unit-only run needs no database. Counts are published per phase in
the commit message and in `docs/read-first.md`.

---

## Roadmap

| Phase | Content | Status |
|-------|---------|--------|
| 1 | Docs, contract, skeleton, Docker, CI | ✅ |
| 2 | Domain model, migrations, seed | ⏳ |
| 3 | Auth (JWT + refresh rotation) | ⏳ |
| 4 | Catalog, cart, orders, payment sandbox | ⏳ |
| 5 | Security review, integration + E2E suites | ⏳ |
| 6 | Live deployment (PostgreSQL), screenshots | ⏳ |

---

## Licence

MIT — see `LICENSE`. The domain and the name come from the author's earlier FreshCart
project; the code here is a rewrite.
