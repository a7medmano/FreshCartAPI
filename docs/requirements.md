# FreshCart API — Requirements

> Status: **Phase 1 (approved scope)** · Owner: Ahmed Sobhi · Last updated: 2026-12-27

## 1. Problem

Ahmed already has **FreshCart**, a small shop built as an Angular front end on top of a
single-file "API" (controllers that talk to the database directly, no auth beyond a token
in `localStorage`, no tests, no deployment story).

The store works, but it cannot be shown to an employer or handed to a second developer:
there is no contract, no data model worth defending, no automated test, and no way to run
it from a clean machine.

**This project replaces the back end.** Same domain (products, categories, cart, orders,
payment), same product name, same Angular client — rebuilt as a real ASP.NET Core REST API
that a front-end developer can build against without asking questions, and that a reviewer
can read in an afternoon.

Success is not "more features than the old shop". Success is **one domain done properly,
end to end**: documented contract, tested behaviour, reproducible environment, one live URL.

## 2. Goals

| # | Goal | How we know it worked |
|---|------|-----------------------|
| G1 | A complete, frozen API contract the Angular client can be built against | `docs/api-contract.md` covers every endpoint with request, response and error codes; no endpoint is added later without a contract change |
| G2 | Behaviour is proven, not claimed | Unit + integration + E2E tests green in CI, with counts in the README |
| G3 | Anyone can run it | `docker compose up` on a clean machine serves a working API with seeded data |
| G4 | It runs live | A public demo URL backed by PostgreSQL, plus a screenshot in the README |
| G5 | The author can defend every line | `docs/read-first.md` maps the ten files that carry the design |
| G6 | Marketable skill set | SQL Server is the development database (the Egyptian market asks for it explicitly); the code stays provider-agnostic enough to deploy on free PostgreSQL |

## 3. Non-goals (explicitly out of scope)

These are **rejected on purpose**, not forgotten. Each one is a distributed-systems or
enterprise-pattern cost with no payoff at this size.

- Redis, RabbitMQ, Kafka, any message broker or cache server.
- Microservices, service discovery, API gateway, gRPC between internal services.
- CQRS, event sourcing, full DDD tactical patterns (aggregates, domain events, repositories
  per entity), MediatR pipelines.
- Multi-tenancy, multi-currency, multi-warehouse, tax engines, shipping-rate providers.
- A real payment gateway. Payment is a **sandbox**: deterministic simulated outcomes.
- Admin UI. The Angular client covers the customer journey only; admin operations are
  exercised through the API and documented.
- Email/SMS delivery, password reset by email, 2FA.
- Search infrastructure (Elasticsearch). Product search is SQL `LIKE`/full-text on the
  provider's own index.

If a reviewer asks "why not X", the answer lives in `docs/architecture.md` §7.

## 4. Personas

| Persona | Needs |
|---------|-------|
| **Customer** (anonymous → registered) | Browse and search products, put them in a cart, check out, pay (sandbox), see and cancel their orders |
| **Admin** (staff) | Manage categories and products, see all orders, move orders through their lifecycle |
| **Front-end developer (Mano)** | A contract precise enough to code against without reading the back end |
| **Reviewer / interviewer** | A repo they can read in 30 minutes and find decisions, tests and evidence |

## 5. Scope — what ships

| Area | In scope |
|------|----------|
| Auth | Register, login, JWT access token, rotating refresh token, logout, `me`; roles `Customer` / `Admin` |
| Catalog | Categories CRUD (admin), products CRUD (admin), public product list with search + filters + sort + pagination, product detail by id and by slug |
| Cart | One active cart per customer: add, change quantity, remove, clear, view with computed totals |
| Orders | Checkout from cart (stock check + price snapshot), customer order list/detail/cancel, admin status transitions |
| Payments | Sandbox payment intent per order, simulate success/failure, status reflected on the order |
| Cross-cutting | RFC 7807 errors, correlation id, rate limiting on auth, health checks, OpenAPI document, structured logs |
| Delivery | Dockerfile, docker-compose (API + SQL Server, optional PostgreSQL profile), CI workflow, seeded demo data |

## 6. User stories and acceptance criteria

Every story below is testable as written. `AC` lines are the acceptance criteria the
integration tests assert; `R` lines are rules the implementation must hold.

### 6.1 Authentication

**AUTH-01 — Register** · As a visitor I can create a customer account.
- AC1 `POST /api/v1/auth/register` with a valid email and a password of at least 8
  characters returns `201` and a body containing `accessToken`, `refreshToken`,
  `expiresIn`, and `user { id, email, fullName, role }`.
- AC2 The returned `role` is always `Customer`; a request cannot choose its own role.
- AC3 Registering an email that already exists returns `409` with
  `type = .../duplicate-email`; the response never reveals whether the address exists to
  an unauthenticated caller beyond that status.
- AC4 A password shorter than 8 characters, a missing field, or a malformed email returns
  `400` with a per-field `errors` map.
- R1 Passwords are stored only as a salted hash (never logged, never returned).

**AUTH-02 — Login** · As a registered customer I can obtain tokens.
- AC1 Correct credentials return `200` with the same token envelope as AUTH-01.
- AC2 Wrong password and unknown email both return `401` with an identical body and take
  comparable time; the message never distinguishes the two cases.
- AC3 Six failed attempts for the same email inside one minute return `429`.

**AUTH-03 — Refresh** · As a signed-in customer I can renew my session without signing in again.
- AC1 `POST /api/v1/auth/refresh` with a valid, unexpired, unrevoked refresh token returns
  `200` with a **new** access token and a **new** refresh token.
- AC2 The refresh token used in AC1 is revoked by that call; presenting it again returns
  `401` (rotation, not reuse).
- AC3 An expired or revoked refresh token returns `401` with `type = .../invalid-token`.

**AUTH-04 — Logout** · As a signed-in customer I can end my session.
- AC1 `POST /api/v1/auth/logout` with a valid refresh token revokes it and returns `204`.
- AC2 The revoked token can no longer be refreshed (AUTH-03 AC3).

**AUTH-05 — Me** · As a signed-in customer I can read my profile.
- AC1 `GET /api/v1/auth/me` with a valid access token returns `200` with
  `{ id, email, fullName, role, createdAt }` and never returns `passwordHash`.
- AC2 Without a token it returns `401`; with an expired token it returns `401` and
  `type = .../token-expired` so the client knows to refresh.

### 6.2 Categories

**CAT-01 — List categories** · As a visitor I can see the catalogue structure.
- AC1 `GET /api/v1/categories` returns `200` with a non-paged array of
  `{ id, name, slug, productCount }`, sorted by `name`.
- AC2 The endpoint is public (no token required) and cacheable for 60 seconds.

**CAT-02 — Manage categories** · As an admin I can create, rename and delete categories.
- AC1 `POST /api/v1/categories` with `{ name }` returns `201` with a generated `slug`
  and a `Location` header pointing at the new resource.
- AC2 A duplicate name (case-insensitive) returns `409`.
- AC3 `PUT /api/v1/categories/{id}` renames and re-slugifies; `404` if the id is unknown.
- AC4 `DELETE /api/v1/categories/{id}` returns `204`; if the category still has products it
  returns `409` with `type = .../category-not-empty` (no cascading deletes, ever).
- AC5 A `Customer` token on any write returns `403`.

### 6.3 Products

**PRD-01 — Browse products** · As a visitor I can find products.
- AC1 `GET /api/v1/products` returns a page envelope
  `{ items, page, pageSize, totalItems, totalPages }`; defaults `page=1`, `pageSize=20`,
  maximum `pageSize=100`.
- AC2 `?search=` matches product name and description, case-insensitively.
- AC3 `?categoryId=`, `?minPrice=`, `?maxPrice=` filter inclusively and combine with `search`.
- AC4 `?sort=` accepts `name`, `-name`, `price`, `-price`, `createdAt`, `-createdAt`;
  any other value returns `400`.
- AC5 Inactive (soft-deleted) products never appear in the public list or detail.
- AC6 `?page=0` or `?pageSize=1000` is clamped or rejected per the contract, never a 500.

**PRD-02 — Product detail** · As a visitor I can open one product.
- AC1 `GET /api/v1/products/{id}` returns `200` with the full product, including
  `category { id, name, slug }` and `inStock`.
- AC2 `GET /api/v1/products/slug/{slug}` returns the same body for the slug.
- AC3 Unknown id or inactive product returns `404`.

**PRD-03 — Manage products** · As an admin I can maintain the catalogue.
- AC1 `POST /api/v1/products` with `{ name, description, price, stockQuantity, categoryId,
  imageUrl? }` returns `201` and a `Location` header.
- AC2 `price <= 0` returns `400`; `stockQuantity < 0` returns `400`; unknown `categoryId`
  returns `400` with `errors.categoryId`.
- AC3 `PUT /api/v1/products/{id}` updates the editable fields; slug is regenerated only when
  the name changes.
- AC4 `DELETE /api/v1/products/{id}` is a soft delete (`isActive = false`) and returns
  `204`; the product stays referenced by historical orders.
- AC5 `PATCH /api/v1/products/{id}/stock` with `{ quantity }` adjusts stock atomically and
  returns the new value; a negative resulting stock returns `409`.

### 6.4 Cart

**CART-01 — Add to cart** · As a customer I can add a product.
- AC1 `POST /api/v1/cart/items` with `{ productId, quantity }` returns `200` with the whole
  cart, including the new line and recomputed `subtotal`.
- AC2 Adding a product already in the cart increments the quantity rather than duplicating
  the line (unique `(cartId, productId)`).
- AC3 `quantity <= 0` returns `400`; a quantity above available stock returns `409`
  `type = .../insufficient-stock` and does not change the cart.
- AC4 A first add creates the customer's cart implicitly; a customer never has two carts.
- AC5 Without a token the call returns `401`.

**CART-02 — Change quantity** · As a customer I can correct a line.
- AC1 `PUT /api/v1/cart/items/{productId}` with `{ quantity }` sets the absolute quantity
  and returns the whole cart.
- AC2 `quantity = 0` removes the line (same result as CART-03).
- AC3 A product that was deactivated after being added returns `409`
  `type = .../product-unavailable` on any cart read or write that includes it.

**CART-03 — Remove a line / clear the cart**
- AC1 `DELETE /api/v1/cart/items/{productId}` returns `200` with the cart; removing a line
  that is not there returns `404`.
- AC2 `DELETE /api/v1/cart` empties the cart and returns `204`.

**CART-04 — View the cart**
- AC1 `GET /api/v1/cart` returns `{ items[], subtotal, itemCount }` where each item carries
  the **current** product price and `lineTotal`, so the UI never computes money itself.
- AC2 An empty cart returns `200` with `items: []` and `subtotal: 0` (never `404`).

### 6.5 Orders

**ORD-01 — Checkout** · As a customer I can turn my cart into an order.
- AC1 `POST /api/v1/orders` with `{ shippingAddress {...}, paymentMethod: "Sandbox" }`
  returns `201` with the order, its `orderNumber`, `status = "Pending"`, `paymentStatus =
  "Unpaid"`, the ordered lines and the money breakdown.
- AC2 Prices are **snapshotted** at checkout: `orderItems[].unitPrice` keeps the price at
  the moment of ordering even if the product price changes later.
- AC3 Stock is decremented inside the same transaction as order creation; if any line lacks
  stock the whole call returns `409` `type = .../insufficient-stock`, names the offending
  product ids, and nothing is written.
- AC4 The cart is emptied on success; a failed checkout leaves the cart untouched.
- AC5 Replaying the same request with the same `Idempotency-Key` header returns the first
  order (`200`) instead of creating a second one.
- AC6 Checkout with an empty cart returns `409` `type = .../cart-empty`.

**ORD-02 — My orders** · As a customer I can see my history.
- AC1 `GET /api/v1/orders` returns a page of the caller's orders, newest first, each with
  `orderNumber`, `status`, `total`, `itemCount`, `createdAt`.
- AC2 A customer never sees another customer's order: `GET /api/v1/orders/{id}` for a
  foreign order returns `404` (not `403` — no existence leak).

**ORD-03 — Order detail** · As a customer I can open one order.
- AC1 `GET /api/v1/orders/{id}` returns the order with lines, shipping address, money
  breakdown and the latest payment attempt.

**ORD-04 — Cancel** · As a customer I can cancel before it ships.
- AC1 `POST /api/v1/orders/{id}/cancel` on a `Pending` order returns `200` with
  `status = "Cancelled"` and returns the stock to the catalogue.
- AC2 Cancelling a `Shipped`, `Delivered` or already `Cancelled` order returns `409`
  `type = .../invalid-status-transition`.
- AC3 Cancelling an order whose payment succeeded marks the payment `Refunded` (sandbox).

**ORD-05 — Admin transitions** · As an admin I can move orders forward.
- AC1 `PATCH /api/v1/orders/{id}/status` with `{ status }` accepts only transitions allowed
  by the state machine in `docs/architecture.md` §6; anything else returns `409`.
- AC2 `GET /api/v1/orders?all=true` (admin only) lists every customer's orders and supports
  `?status=` filtering.

### 6.6 Payments (sandbox)

**PAY-01 — Start a payment**
- AC1 `POST /api/v1/payments/{orderId}/intent` on the caller's unpaid order returns `201`
  with `{ paymentId, orderId, amount, currency, status: "Pending", sandboxOutcomeUrl }`.
- AC2 Starting a second intent for an already-paid order returns `409`.
- AC3 The amount always equals the order total; the client cannot send an amount.

**PAY-02 — Simulate the outcome**
- AC1 `POST /api/v1/payments/{paymentId}/confirm` with `{ outcome: "succeeded" }` returns
  `200`, sets the payment `Succeeded`, and moves the order to `Paid`.
- AC2 `{ outcome: "failed" }` sets the payment `Failed` and leaves the order `Pending` so the
  customer can retry.
- AC3 Confirming an already-settled payment returns `409` (no double settlement).
- AC4 A sandbox secret header (`X-Sandbox-Secret`) is required; a wrong secret returns `401`.

**PAY-03 — Payment status**
- AC1 `GET /api/v1/payments/{orderId}` returns the latest attempt for the caller's order with
  `{ paymentId, status, amount, createdAt, settledAt }`.

### 6.7 Platform

**SYS-01 — Health**
- AC1 `GET /health/live` returns `200` while the process is up and touches no dependency.
- AC2 `GET /health/ready` returns `200` only when the database answers; otherwise `503`.

**SYS-02 — Errors**
- AC1 Every error response is `application/problem+json` with `type`, `title`, `status`,
  `detail`, `traceId` and, for validation failures, an `errors` map keyed by field.
- AC2 No stack trace, connection string or SQL text ever reaches a response body.

**SYS-03 — Correlation**
- AC1 Every response carries `X-Correlation-Id`; a client-supplied value is echoed, and it
  appears in the matching log line and in `problemDetails.traceId`.

**SYS-04 — Rate limiting**
- AC1 Auth endpoints allow 10 requests per minute per IP; exceeding it returns `429` with
  `Retry-After`.
- AC2 Catalogue read endpoints are not rate limited below 100 requests per minute per IP.

**SYS-05 — API document**
- AC1 `GET /openapi/v1.json` returns an OpenAPI 3 document that lists every endpoint in
  `docs/api-contract.md`.
- AC2 A human-readable API reference is served at `/scalar/v1` in Development.

## 7. Non-functional requirements

| Area | Requirement |
|------|-------------|
| Performance | `GET /products` p95 under 300 ms with 10 000 seeded products on the compose stack; every list endpoint is paginated |
| Correctness | Money is `decimal(18,2)` in EGP everywhere; no `double`/`float` for money at any layer |
| Security | OWASP Top 10 reviewed in Phase 5: hashed passwords, hashed refresh tokens, no secrets in git, authorization on every mutating route, input validation on every DTO, CORS locked to configured origins |
| Reliability | Checkout is transactional; concurrent checkouts of the last unit cannot both succeed (row concurrency token) |
| Observability | Structured JSON logs with correlation id, request duration, status code; health endpoints |
| Portability | `docker compose up` on a clean machine, with a seeded database, no manual steps |
| Maintainability | Test pyramid: unit for domain rules, integration for endpoints against a real database, one E2E happy path |
| Compatibility | Development on SQL Server 2022; the same model runs on PostgreSQL 16 for the hosted demo |

## 8. Domain rules (invariants)

1. One cart per customer, created lazily.
2. A cart line is unique per `(cart, product)`; quantity is a positive integer.
3. `CartItem` never stores money — it always shows the product's current price.
4. `OrderItem` always stores money — the price at checkout time.
5. Stock never goes negative; stock changes happen inside a transaction with a concurrency
   check.
6. Order status machine (see `docs/architecture.md` §6): `Pending → Paid → Processing →
   Shipped → Delivered`, plus `Pending → Cancelled` and `Paid → Refunded`. Every other
   transition is rejected with `409`.
7. Deleting a product is a soft delete; deleting a category with products is refused.
8. A refresh token is single-use: using it rotates it and revokes the previous one.
9. Money is EGP; the currency code is stored on the order, not assumed by the client.

## 9. Definition of Done (project level)

1. Every story in §6 implemented, with tests.
2. `docs/architecture.md` matches the code (diagram, ERD, decisions).
3. Schema created by EF Core migrations, with seed data.
4. Authentication tested end to end (register, login, refresh rotation, authorization).
5. Unit tests for domain rules.
6. Integration tests for every endpoint group against a real database.
7. One E2E test of the customer journey: register → browse → cart → order → pay → see order.
8. Security review documented (`docs/security-review.md`).
9. `docker compose up` works from a clean machine.
10. CI runs build + tests on every push (Actions minutes resume 2027-01-01).
11. Live demo URL, PostgreSQL-backed, seeded.
12. README with screenshots, endpoint table, run instructions; API docs published.
13. Repository structure documented in `docs/` (this file, architecture, contract, read-first).

## 10. Assumptions and open questions

| # | Assumption | If it turns out wrong |
|---|-----------|----------------------|
| A1 | Single currency (EGP) is acceptable for the demo | Add a `currency` column everywhere and a conversion table — cost is one migration plus DTO changes |
| A2 | Payment stays a sandbox; no gateway credentials | Real gateway = webhook endpoint with signature verification, idempotent settlement, and a retry story |
| A3 | Admin users are seeded, not registered | Add an invite flow (token by email) — email delivery becomes a dependency |
| A4 | Free hosting for the demo is PostgreSQL | If a free SQL Server host is found, the provider switch flips and the migration set already exists |
| A5 | English-only responses; the Angular client owns localisation | Add `Accept-Language` and a resource layer |
