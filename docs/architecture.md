# FreshCart API — Architecture

> Status: **Phase 1** · Last updated: 2026-12-27 · Companion docs: [requirements](requirements.md) · [API contract](api-contract.md) · [read-first](read-first.md)

## 1. Constraints that shaped this design

| Constraint | Consequence |
|-----------|-------------|
| One developer, six days of work after this phase | One deployable, no distributed pieces, no pattern that needs a second service to pay off |
| Portfolio for an **Advanced Junior** role, reviewed by interviewers | Engineering *standards* visible: tests, migrations, decisions written down, reproducible environment. Not architecture astronautics |
| Egyptian market asks for **SQL Server** (16 of 22 job ads we sampled) | SQL Server is the development database |
| Free hosting for a live demo is **PostgreSQL** | The persistence model must not be SQL-Server-only — see §8 |
| Reviewer must read it in one sitting | Folder structure mirrors the concepts; every decision has a cost written next to it |

## 2. System shape

One ASP.NET Core process, one relational database, one HTTP contract.

```
┌────────────────────────┐        HTTPS/JSON         ┌──────────────────────────────────┐
│  Angular client (Mano) │ ────────────────────────► │  FreshCart API (ASP.NET Core 10) │
└────────────────────────┘                           │                                  │
                                                     │  Minimal API endpoints           │
┌────────────────────────┐                           │  → Application services          │
│  curl / Scalar / tests │ ────────────────────────► │  → Domain rules                  │
└────────────────────────┘                           │  → EF Core                       │
                                                     └───────────────┬──────────────────┘
                                                                     │
                                          ┌──────────────────────────┴──────────────────┐
                                          │  SQL Server 2022 (dev, compose)              │
                                          │  PostgreSQL 16 (hosted demo)                 │
                                          └─────────────────────────────────────────────┘
```

Deliberately **not** in the picture: cache server, message broker, background worker,
reverse proxy we wrote ourselves, second API. The single process is the design, not a
shortcut — see §7 D1 and D14.

## 3. Repository structure

```
FreshCartAPI/
├── docs/                          requirements, architecture, API contract, read-first, security review
├── src/
│   ├── FreshCart.Domain/          entities, enums, invariants, state machine — no EF, no HTTP, no packages
│   ├── FreshCart.Infrastructure/  EF Core context + configurations, seeder, JWT, password hashing
│   │   ├── Persistence/
│   │   │   ├── Configurations/    one file per bounded area: columns, indexes, conversions
│   │   │   ├── AppDbContext.cs    model, audit stamping, provider-neutral rules
│   │   │   ├── DatabaseProviders.cs  the only place that knows SQL Server vs PostgreSQL
│   │   │   └── DatabaseSeeder.cs  idempotent demo data
│   │   └── Security/
│   ├── FreshCart.Migrations.SqlServer/    migrations for SQL Server (§8)
│   ├── FreshCart.Migrations.PostgreSql/   migrations for PostgreSQL (§8)
│   └── FreshCart.Api/             the HTTP host
│       ├── Endpoints/             route groups, binding only
│       ├── Contracts/             request/response DTOs + validation attributes
│       ├── Application/           use-case services (Phase 4)
│       ├── Common/                ProblemDetails helpers, correlation id, rate limiting, slug
│       ├── Program.cs             composition root
│       └── appsettings*.json
├── tests/FreshCart.Tests/
│   ├── Unit/                      domain rules, model configuration, pipeline smoke tests
│   └── Integration/               WebApplicationFactory + real database (Phase 5)
├── .github/workflows/ci.yml
├── Dockerfile                     multi-stage, non-root, no SDK in the runtime image
├── docker-compose.yml             api + sqlserver (postgres profile for the demo shape)
├── .env.example
├── .editorconfig
└── FreshCart.sln
```

**Domain and Infrastructure are separate assemblies, not folders.** That changed in Phase 2
for a concrete reason: EF Core allows one migration set per `DbContext` per assembly, so two
database providers need two migration assemblies, and a migration assembly has to reference
the assembly that holds the context. Keeping the context inside the API project would have
forced a circular reference. The side effect is a benefit — the compiler now enforces the
dependency rule below instead of a code review doing it.

**Phase 1 shipped `FreshCart.Api` + `FreshCart.Tests`; Phase 2 added `FreshCart.Domain`,
`FreshCart.Infrastructure` and the two migration assemblies.**

## 4. Layers and the dependency rule

| Layer | Owns | May depend on | Must not |
|-------|------|---------------|----------|
| `Endpoints` | Routing, model binding, status codes, OpenAPI metadata | Application, Contracts | Contain business rules or touch `DbContext` |
| `Contracts` | DTOs, validation attributes, page envelopes | nothing | Reference entities |
| `Application` | One method per use case, transaction boundaries, "who may do this" | Domain, Infrastructure interfaces | Return EF entities to the HTTP layer |
| `Domain` | Entities, enums, invariants (`Order.MarkPaid()`, `Cart.AddItem()`) | nothing | Reference EF Core, ASP.NET, or `DateTime.Now` |
| `Infrastructure` | EF Core model + configurations, JWT issuing, sandbox gateway, `IClock` | Domain | Leak provider types into Application |

The rule in one line: **dependencies point inward; HTTP knows about use cases, use cases
know about rules, rules know about nothing.**

*Cost, stated honestly:* folders are not enforced by the compiler. A `using` in the wrong
place compiles fine. Mitigation: an architecture test in Phase 4 (`Domain` must not
reference `Microsoft.EntityFrameworkCore`), plus review. If this ever needs hard
enforcement, the folders become projects with no code change beyond `.csproj` files.

## 5. Request flow

Every request goes through the same pipeline (`Program.cs`):

```
HTTP → CorrelationId → ExceptionHandler(ProblemDetails) → HSTS/HTTPS → CORS
     → RateLimiter → Authentication → Authorization → Endpoint
     → Application service → Domain → EF Core → database
```

Worked example — `POST /api/v1/orders` (checkout):

1. **Correlation id** middleware attaches/echoes `X-Correlation-Id`; the log scope carries it.
2. **Exception handler** converts anything unhandled into RFC 7807 with `traceId`; domain
   exceptions (`InsufficientStockException`, `InvalidStatusTransitionException`) map to
   `409` with a stable `type` URI.
3. **Authentication** validates the JWT signature, issuer, audience and lifetime; the
   endpoint's `RequireAuthorization()` rejects anonymous callers with `401`.
4. **Endpoint** binds `CreateOrderRequest`, validates it (DataAnnotations + endpoint filter),
   reads `Idempotency-Key`, and calls `OrderService.CheckoutAsync(userId, request, key)`.
5. **Application** opens a transaction, loads the cart with its items and the referenced
   products, re-checks stock, snapshots prices and names into `OrderItem`s, decrements
   stock with a concurrency check, creates the `Order` + `OrderStatusHistory` row, empties
   the cart, commits, and returns a `OrderResponse`.
6. **EF Core** emits the SQL; a `DbUpdateConcurrencyException` surfaces as `409`
   `.../concurrent-update`, never a 500.
7. The endpoint maps the result to `201` + `Location: /api/v1/orders/{id}`.

Read paths skip the transaction and project straight to DTOs with `Select` (no change
tracking), which is what keeps list endpoints inside the p95 target in the requirements.

## 6. Order lifecycle

```
             ┌──────────┐   pay ok    ┌──────┐  admin   ┌────────────┐  admin  ┌─────────┐  admin  ┌───────────┐
create ────► │ Pending  │ ──────────► │ Paid │ ───────► │ Processing │ ──────► │ Shipped │ ──────► │ Delivered │
             └────┬─────┘             └──┬───┘          └────────────┘         └─────────┘         └───────────┘
                  │ cancel                │ refund
                  ▼                       ▼
             ┌───────────┐          ┌──────────┐
             │ Cancelled │          │ Refunded │
             └───────────┘          └──────────┘
```

Allowed transitions are a single `switch` in `Domain/OrderStatus.cs`. Anything not in the
table returns `409 invalid-status-transition`. Cancelling from `Pending` returns stock;
cancelling after payment also marks the payment `Refunded` (sandbox). `Delivered` is
terminal.

## 7. Decisions and trade-offs

Each decision lists what it buys and **what it costs**. A decision without a cost is a
decision nobody thought about.

### D1 — One deployable, four projects (revised in Phase 2)

**Chosen:** one deployable process, four assemblies: `FreshCart.Domain` (no package
references at all), `FreshCart.Infrastructure`, `FreshCart.Api`, plus one migration assembly
per database provider.
**Alternatives:** a single API project with layered folders (the Phase 1 layout); vertical
slices; microservices.
**Buys:** the dependency direction is enforced by the compiler — `FreshCart.Domain` cannot
reference EF Core or ASP.NET because it has no package references to do it with; a change to
the domain cannot silently reach into the database layer; and two migration assemblies become
possible, which is what the dual-provider decision (§8) needs.
**Costs:** two more `.csproj` files and a project graph to read; a change to the domain
rebuilds three projects; more ceremony per new folder. **Why the split happened:** EF Core
keeps one migration set per context per assembly, so PostgreSQL migrations needed their own
assembly, and that assembly must reference the context — a project cycle if the context lived
in the API project. **Mitigation for the extra ceremony:** `Application` and `Contracts` stay
inside the API project until Phase 4 shows whether they need to move.
**Why not microservices:** with one database and one developer, splitting adds network
failure modes, distributed transactions across cart→order→payment, and deployment overhead
with zero benefit at this size. The requirement ceiling forbids it anyway.

### D2 — Minimal APIs, not MVC controllers

**Chosen:** `MapGroup("/api/v1")` route groups, one file per area, typed results.
**Buys:** less ceremony per endpoint, endpoints are literally the contract, first-class
OpenAPI metadata, faster startup.
**Costs:** no model-binding magic for complex shapes; filters/binders must be written;
teams used to controllers need a moment. Route groups keep the files from becoming a wall.

### D3 — JWT access token + rotating refresh token stored in the database

**Chosen:** 15-minute access JWT (stateless), 7-day refresh token stored as a SHA-256 hash,
single-use with rotation and revocation on logout.
**Alternatives:** cookie sessions; long-lived JWT; identity server / OIDC provider.
**Buys:** stateless authorization on every request (no session store), real revocation where
it matters (refresh), and it is the exact pattern interviewers ask about.
**Costs:** the client must hold tokens safely — an XSS on the Angular side can steal them.
Mitigation: short access TTL, refresh rotation, no token in URLs, and a documented
`httpOnly` cookie option for production. A DB round-trip happens on refresh only, not on
every request. No external identity provider, so no "sign in with Google" (out of scope).

### D4 — Money as `decimal(18,2)`, currency stored, prices snapshotted on orders

**Chosen:** `decimal` end to end, `numeric(18,2)` in both providers, `Currency` column on
orders and payments, `OrderItem.UnitPrice` frozen at checkout.
**Alternatives:** integer minor units; `double`; price looked up live on order reads.
**Buys:** no floating-point money bugs, historical orders stay correct when prices change.
**Costs:** decimal is slower than int math and needs explicit precision in EF
configuration; a cart total can legitimately differ from the order total minutes later
(the UI must show "prices changed" rather than pretend). Minor-units would be the better
call for a real multi-currency business — documented, not needed here.

### D5 — Cart shows live prices, order snapshots them

**Chosen:** `CartItem` stores quantity only; `OrderItem` stores price + product name.
**Costs:** a cart read joins products (fine, indexed); a stale cart can surprise the user at
checkout — so checkout returns the breakdown and the client shows it before payment.

### D6 — Soft delete for products, hard refusal for categories with products

**Chosen:** `Product.IsActive = false` + a global query filter; `DELETE /categories/{id}`
returns `409` when products reference it.
**Buys:** order history never breaks, no orphan rows, no cascading deletes that silently
destroy financial records.
**Costs:** every product query needs the filter (global filter handles it, but admin views
must call `IgnoreQueryFilters()` deliberately), and the unique `slug` index now blocks
reusing a slug of a deleted product — accepted, documented. The category-delete check is one of
those deliberate calls: it counts **inactive** products too, because a soft-deleted product still
holds the foreign key. Counting only active ones let the delete through and the database
answered with a 500 instead of the documented `409 category-not-empty`.

### D7 — Optimistic concurrency on stock, no locks

**Chosen:** an application-managed `int Version` column marked `IsConcurrencyToken()` on
`Product` (and `Order`), incremented by the domain methods that change stock or status; the
loser of a race gets `409 concurrent-update`. **Not** `rowversion` / `xmin`: both are
provider-specific types, and either one breaks the other provider — the exact failure mode
the dual-provider rule exists to prevent.
**Cost:** a manual `UPDATE` issued outside EF will not bump the version, so a concurrent
write that bypasses the application is invisible to the check. Acceptable here because every
write goes through the context; a real high-contention system would use the provider's own
row version and accept provider-specific configuration.
**Alternatives:** `SELECT ... FOR UPDATE`, a stock reservation table, a queue.
**Buys:** no deadlocks, no long transactions, correct under concurrent checkouts of the last
unit, and it works identically on both providers.
**Costs:** the client must retry on `409`; a burst of buyers on one hot product produces
retries instead of queueing. A reservation table is the right answer at high write volume —
out of scope, and it would need a background expiry job (which we banned with the broker).

### D8 — Idempotency key on order creation

**Chosen:** optional `Idempotency-Key` header, stored per user, unique when present;
replays return the original order with `200`.
**Buys:** a dropped response on a flaky network cannot create two orders — the classic
checkout bug.
**Costs:** one nullable column plus a unique index, and the client must generate the key
(the contract tells Mano exactly how: one UUID per checkout attempt, reused only on retry).

### D9 — Errors are RFC 7807 ProblemDetails, always

**Chosen:** one exception-to-problem mapping, stable `type` URIs, `traceId` in every error.
**Buys:** the Angular client branches on `type`, not on English prose; logs correlate with
what the user saw.
**Costs:** a mapping layer to maintain, and discipline: no ad-hoc `{ "error": "..." }` shapes
anywhere, ever.

### D10 — Offset pagination for the catalogue

**Chosen:** `page`/`pageSize` with `totalItems`/`totalPages`.
**Alternatives:** cursor pagination.
**Buys:** the UI needs a total count and page numbers; it is trivial to implement on both
providers.
**Costs:** deep pages get slower (`OFFSET 10000`) and the list can shift when items are
inserted. Acceptable for a catalogue; order history is a candidate for cursors later.

### D11 — In-process rate limiting

**Chosen:** ASP.NET Core rate limiter, fixed window, per IP on auth endpoints.
**Buys:** brute-force protection with zero infrastructure.
**Costs:** limits are per instance, so they multiply when the API scales out; a restart
resets counters. Redis would fix it — banned by the scope, and one instance is the reality.

### D12 — Seeding as idempotent code, not `HasData`

**Chosen:** a `DatabaseSeeder` that upserts a fixed catalogue on startup when
`Seed:Enabled=true`.
**Buys:** realistic demo data, idempotent on every boot, no giant migration files.
**Costs:** seed changes are code changes (reviewable, which is the point); `HasData` would
put it in the migration history instead — tempting, but it bloats migrations and forces
fixed ids everywhere.

### D13 — URL versioning (`/api/v1`)

**Chosen:** version in the path.
**Buys:** visible, cache-friendly, trivial for a client to switch, works with every proxy.
**Costs:** a breaking change means a new route group and duplicated endpoints during
migration; header/media-type versioning is more elegant and harder to debug in a browser.

### D14 — No cache, no queue, no background worker

**Chosen:** nothing between the API and the database.
**Buys:** one failure mode, one deployment artifact, everything debuggable with `docker logs`.
**Costs:** every read hits the database (mitigated by indexes and by projecting only what
the response needs); no async work means no email sending, no reservation expiry job. If
those requirements arrive, that is the moment to add a worker and a broker — with the cost
of operating them, which is why they are out of scope now.

### D15 — Integration tests against a real database, unit tests against nothing

**Chosen:** unit tests for domain rules; integration tests that build a **throwaway PostgreSQL
database from the real migrations**, seed the minimum data, boot the real HTTP pipeline against
it with `WebApplicationFactory`, and drop the database afterwards. The server comes from
`TEST_DATABASE_CONNECTION` (the CI service container, or any PostgreSQL you point it at).
**Alternatives:** EF Core InMemory provider; SQLite in-memory; Testcontainers; mocks everywhere.
**Buys:** tests catch provider-specific SQL, constraints, transactions and — twice now — the
authorization pipeline itself. The InMemory provider silently accepts things PostgreSQL rejects.
Testcontainers was dropped because the build machine has no Docker; a connection string is one
environment variable in CI and one in the developer's shell.
**Costs:** the suite needs a reachable PostgreSQL. Mitigation: `Skip.IfNot` on the connection
variable, so the integration tests report as **skipped** rather than passing quietly, and
`dotnet test --filter Category=Unit` runs the fast suite with no database at all.

### D16 — Claims keep the names the tokens are written with

**Chosen:** `JwtBearerOptions.MapInboundClaims = false`, `RoleClaimType = "role"`,
`NameClaimType = "sub"`. The token issuer writes `sub`, `email`, `role`, `fullName`; the pipeline
sees exactly those.
**Alternatives:** leave the default mapping on and use the long WS-Federation claim types
(`http://schemas.microsoft.com/ws/2008/06/identity/claims/role`) everywhere.
**Buys:** the claim names in the code, the token, the tests and the contract are the same four
short strings. No translation layer to forget.
**Costs:** nothing may depend on the long claim types, and any third-party JWT accepted later
would have to match. The bug this decision closes is worth naming: with mapping on and
`RoleClaimType = "role"`, `role` was rewritten to the long URI, so `RequireRole("Admin")` never
matched. A valid admin token got `403` on every admin route, while every "customer is refused"
test kept passing for the wrong reason. Two tests pin it now: a unit test that round-trips a real
token through the real validation parameters, and an integration matrix that hits every admin
endpoint with both roles.

## 8. Database provider strategy (SQL Server + PostgreSQL)

**Decision: one EF Core model, two providers, chosen by configuration, with a migration set
per provider.**

- Development and `docker compose` run **SQL Server 2022** — the skill the market asks for,
  the one Ahmed is learning, and the one whose tooling (SSMS/Azure Data Studio) he can
  practice.
- The hosted demo runs **PostgreSQL 16** on a free tier — the only realistic free hosting.
- `Database:Provider` = `SqlServer` | `PostgreSql`. `PersistenceServiceCollectionExtensions`
  reads it and calls `UseSqlServer` or `UseNpgsql`. Nothing else in the codebase knows which
  one is live.

Rules that keep one model working on both:

| Concern | Rule | Why |
|---------|------|-----|
| Ids | `Guid` generated **in the application** (`Guid.CreateVersion7()`) | `NEWSEQUENTIALID()` is SQL Server-only; `gen_random_uuid()` is PostgreSQL-only; app-side ids are also sortable |
| Concurrency | `uint Version` with `IsRowVersion()` | maps to `rowversion` on SQL Server and to the `xmin` system column on PostgreSQL |
| Strings | explicit `HasMaxLength`, case-normalised values (email, slug) stored lowercase | SQL Server collation is case-insensitive by default, PostgreSQL is not — normalise once, on write |
| Timestamps | `DateTimeOffset` in UTC, converted on write | `datetime2` vs `timestamptz` differ; storing UTC everywhere removes the argument |
| Decimals | `HasPrecision(18, 2)` explicitly on every money column | PostgreSQL `numeric` defaults differ from `decimal(18,2)` |
| Enums | stored as `string` with `HasConversion<string>()` and a `CHECK`-style max length | readable rows in both engines, no ordinal drift |
| Search | `EF.Functions.Like` on a lowered column | no provider-specific full-text syntax in the model |
| Migrations | `src/FreshCart.Migrations.SqlServer` and `src/FreshCart.Migrations.PostgreSql`, selected at runtime by `DatabaseProviders.MigrationsAssemblyFor`, generated with `dotnet ef migrations add <Name> --project src/FreshCart.Migrations.<Provider> --startup-project src/FreshCart.Api -- --provider <Provider>` | EF Core keeps one migration set per `DbContext` **per assembly**; two sets in one assembly collide |

**Costs, stated plainly:** two migration sets to keep in sync (every model change is two
`migrations add` commands against `src/FreshCart.Migrations.SqlServer` and
`src/FreshCart.Migrations.PostgreSql`; the second set is not optional, and a model change
without it breaks the hosted demo); a model
that must stay inside the intersection of both providers (no `hierarchyid`, no
`jsonb`-only queries, no `rowversion`-typed business logic); CI needs both providers if we
want to prove the PostgreSQL path (we run the integration suite on SQL Server and a
PostgreSQL smoke test on deploy); and the `xmin` mapping is subtle enough to deserve a test.

**Alternatives considered:**
1. *SQL Server only, demo on a free SQL Server host.* Cheapest to build, but free SQL Server
   hosting is scarce, slow to provision and frequently suspended — a live demo URL is a DoD
   item, and it should not depend on a hobby host's mood.
2. *PostgreSQL only.* Simplest code, but it drops the exact skill the market and the user
   asked for; the developer would practise the wrong dialect for the interviews.
3. *SQLite for dev, SQL Server for demo.* SQLite cannot reproduce the constraints,
   concurrency or types we actually care about; tests would pass on behaviour that breaks in
   production.
4. *A repository abstraction per provider.* Over-engineering: EF Core **is** the abstraction.
   Wrapping it doubles the code and hides LINQ translation problems until runtime.

The dual-provider setup is the only option that keeps the learning target and the demo
target in one codebase — and the discipline it forces (no provider-specific model) is a
standard interview topic in its own right.

## 9. Data model

### 9.1 ERD

```mermaid
erDiagram
    USERS ||--o{ REFRESH_TOKENS : "issues"
    USERS ||--|| CARTS : "owns"
    USERS ||--o{ ORDERS : "places"
    CATEGORIES ||--o{ PRODUCTS : "groups"
    CARTS ||--o{ CART_ITEMS : "contains"
    PRODUCTS ||--o{ CART_ITEMS : "referenced by"
    ORDERS ||--o{ ORDER_ITEMS : "contains"
    PRODUCTS ||--o{ ORDER_ITEMS : "snapshotted as"
    ORDERS ||--o{ PAYMENTS : "paid by"
    ORDERS ||--o{ ORDER_STATUS_HISTORY : "audits"
    USERS ||--o{ ORDER_STATUS_HISTORY : "changed by"

    USERS {
        uuid id PK
        varchar(256) email UK "stored lowercase"
        varchar(255) password_hash
        varchar(200) full_name
        varchar(20) role "Customer|Admin"
        timestamptz created_at
        timestamptz updated_at
    }
    REFRESH_TOKENS {
        uuid id PK
        uuid user_id FK
        char(64) token_hash UK "sha256 hex"
        timestamptz expires_at
        timestamptz created_at
        timestamptz revoked_at "null = active"
        uuid replaced_by_token_id FK "rotation chain"
    }
    CATEGORIES {
        uuid id PK
        varchar(120) name
        varchar(140) slug UK
        varchar(500) description "null"
        timestamptz created_at
        timestamptz updated_at
    }
    PRODUCTS {
        uuid id PK
        varchar(200) name
        varchar(220) slug UK
        varchar(2000) description
        numeric(18,2) price
        char(3) currency "EGP"
        int stock_quantity
        uuid category_id FK
        varchar(500) image_url "null"
        bool is_active "soft delete"
        uint version "rowversion / xmin"
        timestamptz created_at
        timestamptz updated_at
    }
    CARTS {
        uuid id PK
        uuid user_id FK,UK
        timestamptz created_at
        timestamptz updated_at
    }
    CART_ITEMS {
        uuid id PK
        uuid cart_id FK
        uuid product_id FK
        int quantity
        timestamptz created_at
        timestamptz updated_at
    }
    ORDERS {
        uuid id PK
        varchar(20) order_number UK "FC-2026-000123"
        uuid user_id FK
        varchar(20) status
        varchar(20) payment_status
        numeric(18,2) subtotal
        numeric(18,2) shipping_cost
        numeric(18,2) total
        char(3) currency
        varchar(200) shipping_full_name
        varchar(30) shipping_phone
        varchar(300) shipping_street
        varchar(100) shipping_city
        varchar(100) shipping_governorate
        varchar(20) shipping_postal_code "null"
        varchar(500) notes "null"
        varchar(64) idempotency_key "null, unique per user"
        timestamptz created_at
        timestamptz updated_at
        timestamptz paid_at "null"
        timestamptz cancelled_at "null"
    }
    ORDER_ITEMS {
        uuid id PK
        uuid order_id FK
        uuid product_id FK
        varchar(200) product_name "snapshot"
        numeric(18,2) unit_price "snapshot"
        int quantity
        numeric(18,2) line_total
    }
    PAYMENTS {
        uuid id PK
        uuid order_id FK
        varchar(30) provider "Sandbox"
        varchar(64) provider_reference UK
        numeric(18,2) amount
        char(3) currency
        varchar(20) status "Pending|Succeeded|Failed|Refunded"
        varchar(200) failure_reason "null"
        timestamptz created_at
        timestamptz settled_at "null"
    }
    ORDER_STATUS_HISTORY {
        uuid id PK
        uuid order_id FK
        varchar(20) from_status "null on create"
        varchar(20) to_status
        uuid changed_by_user_id FK "null = system"
        varchar(200) reason "null"
        timestamptz changed_at
    }
```

### 9.2 Indexes (and why each exists)

| Table | Index | Serves |
|-------|-------|--------|
| users | `UX_users_email` unique | login lookup, duplicate registration |
| refresh_tokens | `UX_refresh_tokens_token_hash` unique | refresh lookup by hash |
| refresh_tokens | `IX_refresh_tokens_user_id` | "revoke all sessions for user" |
| categories | `UX_categories_slug` unique | detail by slug, URL stability |
| products | `UX_products_slug` unique | product page by slug |
| products | `IX_products_category_id_is_active` | catalogue filtered by category |
| products | `IX_products_is_active_price` | price sort/filter on active products |
| products | `IX_products_lower_name` (expression) | prefix search without a full scan |
| cart_items | `UX_cart_items_cart_id_product_id` unique | one line per product (rule 2) |
| cart_items | `IX_cart_items_product_id` | "who has this in a cart" checks |
| orders | `UX_orders_order_number` unique | human-facing lookup |
| orders | `IX_orders_user_id_created_at` (desc) | "my orders", newest first |
| orders | `UX_orders_user_id_idempotency_key` unique, filtered `idempotency_key IS NOT NULL` | replay protection |
| order_items | `IX_order_items_order_id` | order detail read |
| order_items | `IX_order_items_product_id` | sales history per product |
| payments | `UX_payments_provider_reference` unique | sandbox/gateway idempotency |
| payments | `IX_payments_order_id` | latest attempt per order |
| order_status_history | `IX_order_status_history_order_id_changed_at` | audit trail read |

Not indexed on purpose: `orders.status` (low cardinality, admin filters are rare and always
bounded by date), `products.description` (a full-text index is a Phase 4 decision, taken
only if the p95 target in the requirements fails).

### 9.3 Transaction boundaries

| Use case | Transaction | Concurrency |
|----------|-------------|-------------|
| Checkout (`POST /orders`) | one transaction: stock decrement + order + items + history + cart clear | row version on each `Product` |
| Payment confirm | one transaction: payment row + order status + history | row version on `Order` |
| Cancel order | one transaction: status + stock return + optional refund | row version on `Order` |
| Cart mutations | single `SaveChanges` | unique `(cart, product)` |
| Catalogue writes | single `SaveChanges` | unique `slug` |

Reads never open an explicit transaction; they project to DTOs with `AsNoTracking`.

## 10. Cross-cutting concerns

| Concern | Approach |
|---------|----------|
| Configuration | `appsettings.json` → `appsettings.{Environment}.json` → environment variables (double underscore). No secret ever in git; `.env.example` documents the names |
| Validation | DataAnnotations on DTOs + one endpoint filter that turns failures into `400` ProblemDetails with an `errors` map; cross-entity rules live in Application services |
| Logging | built-in `ILogger` with JSON console formatter in containers; one log line per request with method, path, status, duration, correlation id |
| Errors | `ProblemDetails` everywhere; domain exceptions → `409`; unknown → `500` with a generic detail and the `traceId` only |
| Security | hashed passwords (PBKDF2 via `PasswordHasher<T>`), hashed refresh tokens, HTTPS + HSTS outside Development, CORS allow-list from config, rate limiting on auth, no secrets in logs, authorization on every mutating route |
| Health | `/health/live` (process) and `/health/ready` (database probe) |
| API docs | built-in OpenAPI at `/openapi/v1.json`, Scalar UI at `/scalar/v1` in Development |
| Testing | unit (domain) · integration (endpoints + real DB) · E2E (one journey) — see D15 |

## 11. Build order (what lands when)

| Phase | Content | Done when |
|-------|---------|-----------|
| **1 (this commit)** | Docs, contract, solution skeleton, EF Core wired, Docker, CI, README | `dotnet build` and `dotnet test` green |
| 2 | Domain entities, EF configurations, migrations (both providers), seed | ✅ Schema created by migration on a clean database |
| 3 | Auth (register, login, refresh rotation, logout, `me`), JWT wiring, rate limiting | AUTH stories green with tests |
| 4 | Categories, products, cart, orders, payment sandbox | Every story in the requirements green |
| 5 | Security review, integration + E2E suites, CI green, Docker verification from a clean machine | DoD items 5–10 |
| 6 | Deployment (PostgreSQL), screenshots, README polish, `read-first.md` final pass | DoD items 11–13 |

## 12. Risks

| Risk | Impact | Mitigation |
|------|--------|-----------|
| Dual-provider drift | Demo breaks on PostgreSQL after working on SQL Server | CI check that both migration sets are current; PostgreSQL smoke test before deploy |
| Six-day budget | Features cut late, quality drops | Scope is already the minimum coherent shop; phases are ordered so the demo is runnable from Phase 4 |
| Free-tier cold starts | Live demo looks broken in an interview | Keep-alive ping, and a screenshot + recorded walkthrough in the README as the fallback |
| Token handling in the Angular client | XSS exposure | Short access TTL, rotation, documented `httpOnly` cookie option |
| Over-engineering relapse | Complexity with no payoff | The banned list in the requirements is a hard ceiling; every addition needs a decision entry here |
