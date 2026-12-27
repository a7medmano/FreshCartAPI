# FreshCart API — HTTP Contract (v1)

> **This is the source of truth for the Angular client.** If the code and this document
> disagree, the code is wrong. Status: **Phase 1, frozen for front-end work** ·
> Last updated: 2026-12-27

- Base URL (local): `http://localhost:5080`
- Base path: `/api/v1`
- Content type: `application/json; charset=utf-8` (errors: `application/problem+json`)
- Encoding: UTF-8, camelCase property names, no `null` fields omitted unless stated

---

## 1. Conventions

| Topic | Rule |
|-------|------|
| Versioning | Version lives in the path (`/api/v1`). A breaking change creates `/api/v2`; v1 keeps working during migration |
| Ids | UUID v7 strings, e.g. `"0193b6a1-8f2c-7c31-9a4e-3f9a1d2b7c55"` |
| Dates | ISO 8601 UTC with `Z`, e.g. `"2026-12-27T21:15:00Z"`. Never local time, never a date-only string |
| Money | JSON **number** with at most 2 decimals (`129.99`), plus a `currency` field (`"EGP"`). The client never computes money; it displays what the API returns |
| Booleans | `true` / `false` |
| Enums | Upper-camel strings (`"Pending"`, `"Succeeded"`). See §9 |
| Pagination | 1-based `page`, `pageSize` (default 20, max 100). Envelope in §4 |
| Idempotency | `Idempotency-Key` request header on `POST /orders` only (UUID, client-generated) |
| Correlation | Every response carries `X-Correlation-Id`; send your own to correlate client and server logs |
| Auth | `Authorization: Bearer <accessToken>` on every endpoint marked 🔒 |
| CORS | Allowed origins come from configuration (`Cors:AllowedOrigins`), default `http://localhost:4200` |

---

## 2. Authentication flow

```
POST /auth/register or /auth/login
        │
        ▼
{ accessToken (15 min), refreshToken (7 days), expiresIn, user }
        │
        │  any 🔒 call ──► 401 urn:freshcart:error:token-expired
        ▼
POST /auth/refresh { refreshToken }   ← the refresh token is single-use
        │
        ▼
new accessToken + new refreshToken (the old refresh token is now revoked)
```

Rules the client must follow:

1. Store both tokens in memory or `localStorage` (see §11 for the trade-off); never in a URL.
2. On `401` with `code = "token-expired"`, refresh **once** and replay the original request.
   If the refresh also returns `401`, clear the session and route to login.
3. Persist the **new** refresh token after every refresh; the old one is dead immediately.
4. `logout` revokes the refresh token; a client-side token wipe alone is not a logout.

---

## 3. Error model

Every non-2xx response is RFC 7807 `application/problem+json`:

```json
{
  "type": "urn:freshcart:error:insufficient-stock",
  "title": "Insufficient stock",
  "status": 409,
  "detail": "Product 0193b6a1-...-7c55 has 2 left, 5 requested.",
  "instance": "/api/v1/orders",
  "code": "insufficient-stock",
  "traceId": "3f1c9a0b7d2e4c55",
  "errors": null
}
```

Validation failures (`400`) add a per-field map:

```json
{
  "type": "urn:freshcart:error:validation-failed",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "detail": "See the errors property for details.",
  "instance": "/api/v1/auth/register",
  "code": "validation-failed",
  "traceId": "9a2b1c4d5e6f7081",
  "errors": {
    "email": ["Email is not a valid address."],
    "password": ["Password must be at least 8 characters."]
  }
}
```

Clients branch on **`code`** (or the suffix of `type`), never on `detail` text.

### 3.1 Error catalogue

| `code` | HTTP | When | Client should |
|--------|------|------|---------------|
| `validation-failed` | 400 | Any DTO failed validation | Show `errors` next to the fields |
| `invalid-credentials` | 401 | Login with wrong email or password (never says which) | "Email or password is incorrect" |
| `unauthorized` | 401 | No `Authorization` header on a 🔒 endpoint | Route to login |
| `token-expired` | 401 | Access token expired | Refresh once, then replay |
| `invalid-token` | 401 | Refresh token unknown, revoked, expired, or already used | Clear session, route to login |
| `invalid-sandbox-secret` | 401 | Wrong `X-Sandbox-Secret` on payment confirm | Developer error, not a user error |
| `forbidden` | 403 | Authenticated but not allowed (customer hitting an admin route) | Hide admin UI |
| `not-found` | 404 | Resource missing **or** not owned by the caller | Show "not found" |
| `duplicate-email` | 409 | Register with an existing email | "This email is already registered" |
| `duplicate-name` | 409 | Category name already exists | Inline field error |
| `duplicate-slug` | 409 | Product slug collision | Let admin edit the name |
| `category-not-empty` | 409 | Deleting a category that has products | Explain and offer reassignment |
| `insufficient-stock` | 409 | Cart or checkout exceeds available stock | Show available quantity, refresh the cart |
| `product-unavailable` | 409 | Product deactivated after being added | Remove the line and say so |
| `cart-empty` | 409 | Checkout with no items | Route to the shop |
| `invalid-status-transition` | 409 | Order status change not allowed by the state machine | Refresh the order, hide the action |
| `concurrent-update` | 409 | Row version conflict (rare, hot product) | Retry once, then apologise |
| `payment-already-settled` | 409 | Confirming a payment twice | Refresh payment status |
| `payment-not-pending` | 409 | New intent for an already-paid order | Route to the order |
| `rate-limited` | 429 | Too many auth attempts | Wait for `Retry-After` seconds |
| `internal` | 500 | Unhandled server error | Show a generic error **and** the `traceId` |
| `service-unavailable` | 503 | Database not reachable (readiness) | Retry with backoff |

---

## 4. Shared shapes

### 4.1 Page envelope

```json
{
  "items": [ /* ... */ ],
  "page": 1,
  "pageSize": 20,
  "totalItems": 137,
  "totalPages": 7
}
```

`page` is 1-based. `page > totalPages` returns `200` with `items: []` (not `404`).

### 4.2 User

```json
{
  "id": "0193b6a1-8f2c-7c31-9a4e-3f9a1d2b7c55",
  "email": "ahmed@example.com",
  "fullName": "Ahmed Sobhi",
  "role": "Customer",
  "createdAt": "2026-12-27T21:15:00Z"
}
```

### 4.3 Auth envelope

```json
{
  "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...",
  "refreshToken": "7c9f1a2b3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8",
  "tokenType": "Bearer",
  "expiresIn": 900,
  "user": { "id": "...", "email": "ahmed@example.com", "fullName": "Ahmed Sobhi", "role": "Customer", "createdAt": "2026-12-27T21:15:00Z" }
}
```

`expiresIn` is **seconds** until the access token expires.

---

## 5. Auth endpoints

### 5.1 `POST /api/v1/auth/register` — anonymous

Creates a customer account. Role is always `Customer`; the body cannot choose it.

**Request**

```json
{
  "email": "ahmed@example.com",
  "password": "Str0ngPass!",
  "fullName": "Ahmed Sobhi"
}
```

| Field | Type | Rules |
|-------|------|-------|
| `email` | string | required, valid address, ≤ 256 chars, stored lowercase |
| `password` | string | required, 8–72 chars |
| `fullName` | string | required, 2–200 chars |

**Responses**

| Status | Body |
|--------|------|
| `201` | Auth envelope (§4.3) |
| `400` | `validation-failed` with `errors` |
| `409` | `duplicate-email` |
| `429` | `rate-limited` |

---

### 5.2 `POST /api/v1/auth/login` — anonymous

**Request**

```json
{ "email": "ahmed@example.com", "password": "Str0ngPass!" }
```

**Responses**

| Status | Body |
|--------|------|
| `200` | Auth envelope (§4.3) |
| `400` | `validation-failed` |
| `401` | `invalid-credentials` (same body for unknown email and wrong password) |
| `429` | `rate-limited` with `Retry-After` header |

---

### 5.3 `POST /api/v1/auth/refresh` — anonymous

Exchanges a refresh token for a new pair. **The refresh token is single-use**: the one sent
is revoked by this call and a new one is returned.

**Request**

```json
{ "refreshToken": "7c9f1a2b3d4e..." }
```

**Responses**

| Status | Body |
|--------|------|
| `200` | Auth envelope (§4.3) with **new** tokens |
| `400` | `validation-failed` |
| `401` | `invalid-token` (unknown, revoked, expired, or reused) |

---

### 5.4 `POST /api/v1/auth/logout` — anonymous (idempotent)

Revokes the presented refresh token. Returns `204` even if the token was already invalid —
logout must never fail loudly.

**Request**

```json
{ "refreshToken": "7c9f1a2b3d4e..." }
```

**Responses:** `204` (no body) · `400` `validation-failed`.

---

### 5.5 `GET /api/v1/auth/me` 🔒

**Responses:** `200` User (§4.2) · `401` `unauthorized` / `token-expired`.

---

## 6. Category endpoints

### 6.1 `GET /api/v1/categories` — anonymous

Flat list, sorted by `name`, cached for 60 s (`Cache-Control: public, max-age=60`).

```json
[
  { "id": "0193b6a1-...-7c55", "name": "Laptops", "slug": "laptops", "description": "Portable computers", "productCount": 24 }
]
```

| Status | Body |
|--------|------|
| `200` | array of category objects |

---

### 6.2 `GET /api/v1/categories/{id}` — anonymous

`200` category object · `404` `not-found`.

---

### 6.3 `POST /api/v1/categories` 🔒 **Admin**

**Request**

```json
{ "name": "Laptops", "description": "Portable computers" }
```

| Field | Type | Rules |
|-------|------|-------|
| `name` | string | required, 2–120 chars, unique case-insensitively |
| `description` | string? | ≤ 500 chars |

**Responses:** `201` + `Location: /api/v1/categories/{id}` + category object ·
`400` `validation-failed` · `403` `forbidden` · `409` `duplicate-name`.

`slug` is generated from `name` (`"Gaming Laptops"` → `"gaming-laptops"`), lowercased,
non-alphanumerics collapsed to `-`.

---

### 6.4 `PUT /api/v1/categories/{id}` 🔒 **Admin**

Same body as 6.3. `200` category object · `400` · `403` · `404` `not-found` ·
`409` `duplicate-name`. The slug is regenerated only when `name` changes.

---

### 6.5 `DELETE /api/v1/categories/{id}` 🔒 **Admin**

`204` (no body) · `403` · `404` · `409` `category-not-empty` (the category still has
products — **including soft-deleted ones**, because their rows still reference it; nothing is
deleted).

---

## 7. Product endpoints

### 7.1 `GET /api/v1/products` — anonymous

**Query parameters**

| Name | Type | Default | Notes |
|------|------|---------|-------|
| `search` | string | – | matches name and description, case-insensitive, ≤ 100 chars |
| `categoryId` | uuid | – | exact category |
| `minPrice` | number | – | inclusive, ≥ 0 |
| `maxPrice` | number | – | inclusive, ≥ `minPrice` |
| `sort` | string | `name` | `name`, `-name`, `price`, `-price`, `createdAt`, `-createdAt` (`-` = descending) |
| `page` | int | `1` | 1-based, ≥ 1 |
| `pageSize` | int | `20` | 1–100 |

Only active products are returned.

**Response `200`** — page envelope of product summaries:

```json
{
  "items": [
    {
      "id": "0193b6a1-8f2c-7c31-9a4e-3f9a1d2b7c55",
      "name": "ThinkPad X1 Carbon Gen 12",
      "slug": "thinkpad-x1-carbon-gen-12",
      "price": 64999.00,
      "currency": "EGP",
      "stockQuantity": 7,
      "inStock": true,
      "imageUrl": "https://cdn.example.com/products/x1-carbon.jpg",
      "category": { "id": "0193b6a1-...-7c56", "name": "Laptops", "slug": "laptops" }
    }
  ],
  "page": 1,
  "pageSize": 20,
  "totalItems": 137,
  "totalPages": 7
}
```

**Errors:** `400` `validation-failed` (bad `sort`, `minPrice > maxPrice`, `pageSize > 100`).

---

### 7.2 `GET /api/v1/products/{id}` — anonymous

`200` product detail (summary shape + `description`, `createdAt`, `updatedAt`) ·
`404` `not-found` (unknown **or** inactive).

---

### 7.3 `GET /api/v1/products/slug/{slug}` — anonymous

Same body as 7.2, looked up by slug. `404` `not-found`.

---

### 7.4 `POST /api/v1/products` 🔒 **Admin**

**Request**

```json
{
  "name": "ThinkPad X1 Carbon Gen 12",
  "description": "14-inch business ultrabook, 32 GB RAM, 1 TB SSD.",
  "price": 64999.00,
  "stockQuantity": 7,
  "categoryId": "0193b6a1-...-7c56",
  "imageUrl": "https://cdn.example.com/products/x1-carbon.jpg"
}
```

| Field | Type | Rules |
|-------|------|-------|
| `name` | string | required, 2–200 chars |
| `description` | string | required, 10–2000 chars |
| `price` | number | required, `> 0`, ≤ 9 999 999.99, 2 decimals |
| `stockQuantity` | int | required, `>= 0` |
| `categoryId` | uuid | required, must exist |
| `imageUrl` | string? | ≤ 500 chars, absolute `http(s)` URL |

**Responses:** `201` + `Location` + product detail · `400` `validation-failed`
(includes `errors.categoryId` when the category does not exist) · `403` ·
`409` `duplicate-slug`.

---

### 7.5 `PUT /api/v1/products/{id}` 🔒 **Admin**

Full update of the editable fields (same body as 7.4; stock is **not** edited here — see
7.6). `200` product detail · `400` · `403` · `404` · `409` `duplicate-slug`.

---

### 7.6 `PATCH /api/v1/products/{id}/stock` 🔒 **Admin**

Relative stock adjustment, applied atomically.

**Request**

```json
{ "delta": -3 }
```

**Responses**

| Status | Body |
|--------|------|
| `200` | `{ "id": "...", "stockQuantity": 4, "updatedAt": "2026-12-27T21:20:00Z" }` |
| `400` | `validation-failed` (`delta` must be a non-zero integer between -10 000 and 10 000) |
| `403` | `forbidden` |
| `404` | `not-found` |
| `409` | `insufficient-stock` when the result would be negative; nothing changes |

---

### 7.7 `DELETE /api/v1/products/{id}` 🔒 **Admin**

Soft delete (`isActive = false`). `204` · `403` · `404`. Historical orders keep the product
name and price they were placed with.

---

## 8. Cart endpoints

All cart endpoints require 🔒 and operate on the **caller's** cart only. There is no
`cartId` in any path — a cart belongs to a user.

### 8.1 `GET /api/v1/cart`

```json
{
  "items": [
    {
      "productId": "0193b6a1-8f2c-7c31-9a4e-3f9a1d2b7c55",
      "name": "ThinkPad X1 Carbon Gen 12",
      "slug": "thinkpad-x1-carbon-gen-12",
      "imageUrl": "https://cdn.example.com/products/x1-carbon.jpg",
      "unitPrice": 64999.00,
      "quantity": 2,
      "lineTotal": 129998.00,
      "availableStock": 7,
      "isAvailable": true
    }
  ],
  "itemCount": 2,
  "subtotal": 129998.00,
  "currency": "EGP"
}
```

An empty cart is `200` with `items: []`, `itemCount: 0`, `subtotal: 0` — never `404`.
`unitPrice` is the product's **current** price; the cart does not reserve prices.

---

### 8.2 `POST /api/v1/cart/items`

**Request**

```json
{ "productId": "0193b6a1-...-7c55", "quantity": 2 }
```

Adding a product already in the cart **increments** the existing line.

**Responses:** `200` full cart (shape of 8.1) · `400` `validation-failed` (`quantity` ≥ 1) ·
`401` · `404` `not-found` (unknown or inactive product) · `409` `insufficient-stock`
(unchanged cart).

---

### 8.3 `PUT /api/v1/cart/items/{productId}`

Sets the **absolute** quantity for a line.

```json
{ "quantity": 3 }
```

`quantity: 0` removes the line. **Responses:** `200` full cart · `400` `validation-failed` ·
`401` · `404` `not-found` (line not in cart) · `409` `insufficient-stock` /
`product-unavailable`.

---

### 8.4 `DELETE /api/v1/cart/items/{productId}`

`200` full cart · `401` · `404` `not-found` (line not in cart).

---

### 8.5 `DELETE /api/v1/cart`

Empties the cart. `204` · `401`.

---

## 9. Order endpoints

### 9.1 `POST /api/v1/orders` 🔒

Turns the caller's cart into an order.

**Headers**

| Header | Required | Notes |
|--------|----------|-------|
| `Idempotency-Key` | no, **recommended** | UUID generated once per checkout attempt and reused on retry. A replay with the same key returns the original order with `200` instead of creating a second one |

**Request**

```json
{
  "shippingAddress": {
    "fullName": "Ahmed Sobhi",
    "phone": "+201113098718",
    "street": "12 El Nasr Street, Apt 4",
    "city": "Cairo",
    "governorate": "Cairo",
    "postalCode": "11511"
  },
  "notes": "Call before delivery",
  "paymentMethod": "Sandbox"
}
```

| Field | Type | Rules |
|-------|------|-------|
| `shippingAddress.fullName` | string | required, 2–200 |
| `shippingAddress.phone` | string | required, 7–30 chars, `+`, digits, spaces, dashes |
| `shippingAddress.street` | string | required, 5–300 |
| `shippingAddress.city` | string | required, 2–100 |
| `shippingAddress.governorate` | string | required, 2–100 |
| `shippingAddress.postalCode` | string? | ≤ 20 |
| `notes` | string? | ≤ 500 |
| `paymentMethod` | string | required, only `"Sandbox"` in v1 |

**Response `201`** (`Location: /api/v1/orders/{id}`)

```json
{
  "id": "0193b6a1-8f2c-7c31-9a4e-3f9a1d2b7c66",
  "orderNumber": "FC-2026-000123",
  "status": "Pending",
  "paymentStatus": "Unpaid",
  "items": [
    {
      "productId": "0193b6a1-...-7c55",
      "productName": "ThinkPad X1 Carbon Gen 12",
      "unitPrice": 64999.00,
      "quantity": 2,
      "lineTotal": 129998.00
    }
  ],
  "subtotal": 129998.00,
  "shippingCost": 50.00,
  "total": 130048.00,
  "currency": "EGP",
  "shippingAddress": {
    "fullName": "Ahmed Sobhi",
    "phone": "+201113098718",
    "street": "12 El Nasr Street, Apt 4",
    "city": "Cairo",
    "governorate": "Cairo",
    "postalCode": "11511"
  },
  "notes": "Call before delivery",
  "createdAt": "2026-12-27T21:25:00Z",
  "paidAt": null,
  "cancelledAt": null,
  "latestPayment": null
}
```

Prices are **snapshotted**: later price changes never alter this order.

**Responses**

| Status | Body |
|--------|------|
| `201` | order object |
| `200` | order object — replay of an `Idempotency-Key` already used by this user |
| `400` | `validation-failed` |
| `401` | `unauthorized` |
| `409` | `cart-empty` · `insufficient-stock` (with the offending `productId`s in `detail`) · `product-unavailable` |
| `409` | `concurrent-update` — retry once with the **same** idempotency key |

`shippingCost` in v1 is a flat `50.00 EGP`, `0` when `subtotal >= 5000.00`. The rule lives
in one place and is documented here so the UI can preview it.

---

### 9.2 `GET /api/v1/orders` 🔒

**Query parameters:** `page` (default 1), `pageSize` (default 20, max 100),
`status` (optional, §9.4), `all` (`true` = every customer's orders, **Admin only**;
a customer sending `all=true` gets their own orders and no error).

**Response `200`** — page envelope of summaries:

```json
{
  "items": [
    {
      "id": "0193b6a1-...-7c66",
      "orderNumber": "FC-2026-000123",
      "status": "Paid",
      "paymentStatus": "Paid",
      "total": 130048.00,
      "currency": "EGP",
      "itemCount": 2,
      "createdAt": "2026-12-27T21:25:00Z"
    }
  ],
  "page": 1, "pageSize": 20, "totalItems": 3, "totalPages": 1
}
```

Newest first.

---

### 9.3 `GET /api/v1/orders/{id}` 🔒

`200` full order (shape of 9.1, with `latestPayment` filled once a payment exists):

```json
"latestPayment": {
  "paymentId": "0193b6a1-...-7c77",
  "status": "Succeeded",
  "amount": 130048.00,
  "currency": "EGP",
  "createdAt": "2026-12-27T21:26:00Z",
  "settledAt": "2026-12-27T21:26:05Z",
  "failureReason": null
}
```

`404` `not-found` for another customer's order (**not** `403` — no existence leak).

---

### 9.4 Order status values

| Status | Meaning | Who sets it |
|--------|---------|-------------|
| `Pending` | created, not paid | system |
| `Paid` | payment succeeded | payment confirm |
| `Processing` | being prepared | admin |
| `Shipped` | handed to the courier | admin |
| `Delivered` | received | admin |
| `Cancelled` | cancelled before shipping | customer or admin |
| `Refunded` | paid, then refunded | admin |

Payment status values: `Unpaid`, `Paid`, `Refunded`.

Allowed transitions (anything else → `409 invalid-status-transition`):

```
Pending  → Paid, Cancelled
Paid     → Processing, Refunded
Processing → Shipped, Refunded
Shipped  → Delivered
Delivered → (terminal)
Cancelled → (terminal)
Refunded  → (terminal)
```

---

### 9.5 `POST /api/v1/orders/{id}/cancel` 🔒

Cancels the caller's own order. No body.

**Responses:** `200` full order with `status: "Cancelled"` and `cancelledAt` set ·
`401` · `404` `not-found` · `409` `invalid-status-transition` (already shipped, delivered,
cancelled) · `409` `payment-already-settled` if a refund is in progress.

Stock is returned to the catalogue; a succeeded sandbox payment becomes `Refunded`.

---

### 9.6 `PATCH /api/v1/orders/{id}/status` 🔒 **Admin**

**Request**

```json
{ "status": "Shipped", "reason": "Handed to Aramex, AWB 4412" }
```

| Field | Type | Rules |
|-------|------|-------|
| `status` | string | required, one of §9.4 |
| `reason` | string? | ≤ 200, stored in the order's status history |

**Responses:** `200` full order · `400` `validation-failed` · `403` · `404` ·
`409` `invalid-status-transition`.

---

## 10. Payment endpoints (sandbox)

The sandbox simulates a gateway. It has no external calls, no cards, no money movement:
`confirm` decides the outcome deterministically from the `outcome` field.

### 10.1 `POST /api/v1/payments/{orderId}/intent` 🔒

Creates a payment attempt for the caller's own unpaid order. **The client never sends an
amount** — it is the order total, always.

**Request:** empty body.

**Response `201`**

```json
{
  "paymentId": "0193b6a1-...-7c77",
  "orderId": "0193b6a1-...-7c66",
  "amount": 130048.00,
  "currency": "EGP",
  "status": "Pending",
  "createdAt": "2026-12-27T21:26:00Z",
  "settledAt": null,
  "failureReason": null
}
```

**Responses:** `201` · `401` · `404` `not-found` · `409` `payment-not-pending` (order
already paid or cancelled) · `409` `payment-already-settled` (a `Pending` payment already
exists for this order — reuse its `paymentId`).

---

### 10.2 `POST /api/v1/payments/{paymentId}/confirm` 🔒

**Headers:** `X-Sandbox-Secret: <value of Payment:SandboxSecret>` (required).

**Request**

```json
{ "outcome": "succeeded" }
```

| Field | Type | Rules |
|-------|------|-------|
| `outcome` | string | required, `"succeeded"` or `"failed"` |

**Responses**

| Status | Body |
|--------|------|
| `200` | payment object with `status: "Succeeded"` or `"Failed"` (and `settledAt`) |
| `400` | `validation-failed` |
| `401` | `unauthorized` · `invalid-sandbox-secret` |
| `404` | `not-found` |
| `409` | `payment-already-settled` (confirmed twice) |

On `succeeded` the order moves to `Paid` and `paymentStatus` becomes `Paid`. On `failed` the
order stays `Pending` and the customer may create a new intent.

---

### 10.3 `GET /api/v1/payments/{orderId}` 🔒

Returns the **latest** attempt for the caller's order.

`200` payment object · `401` · `404` `not-found` (order has no payment yet).

---

## 11. System endpoints

| Endpoint | Auth | Returns |
|----------|------|---------|
| `GET /health/live` | none | `200 {"status":"Healthy"}` — process only, no database |
| `GET /health/ready` | none | `200` when the database answers, `503` otherwise, with per-check detail |
| `GET /openapi/v1.json` | none | OpenAPI 3 document for every endpoint above |
| `GET /scalar/v1` | none (Development only) | Interactive API reference |

---

## 12. Notes for the Angular client (Mano)

1. **Environment**: `apiBaseUrl = 'http://localhost:5080'` locally; the deployed demo URL
   comes from the back-end owner. No trailing slash.
2. **CORS**: the API allows `http://localhost:4200` by default; ask for another origin to be
   added to `Cors:AllowedOrigins`.
3. **Token storage**: `localStorage` is acceptable for this portfolio project; the
   production-grade option (in-memory access token + `httpOnly` refresh cookie) is
   documented in `architecture.md` D3. Either way: never put a token in a URL.
4. **Interceptor order**: attach `Authorization` → on `401 token-expired`, refresh once →
   replay the original request → if refresh fails, clear the session and route to login.
5. **Idempotency**: generate one `crypto.randomUUID()` when the user lands on checkout and
   keep it until the order succeeds. Reuse it on retry and on double-clicks.
6. **Errors**: map `problem.code` to a message table (§3.1). Show `problem.traceId` in the
   generic error state so a bug report is actionable.
7. **Money**: render `total` + `currency`; never sum prices client-side. The cart response
   already contains `subtotal`, `lineTotal` and `itemCount`.
8. **Pagination**: `page` is 1-based; use `totalPages` for the pager; `pageSize` max is 100.
9. **Dates**: parse as UTC and render in `Africa/Cairo` with the user's locale.
10. **Empty states**: an empty cart is `200` with `items: []`; a page past the end is `200`
    with `items: []`. Only a missing *resource* is `404`.
11. **Out of scope for v1**: image upload (send a URL), admin UI, wishlist, reviews,
    discount codes, guest checkout, multi-currency. Don't design screens for them yet.

---

## 13. What this contract deliberately does not have

- No `PUT` on carts or orders (state changes are explicit actions, not object replacement).
- No PATCH for partial product updates except stock (fewer half-defined shapes).
- No bulk endpoints, no GraphQL, no websockets, no webhooks (the sandbox `confirm` call
  plays the gateway's role).
- No `DELETE` for orders: cancelling is a status transition with audit history.
- No unauthenticated write of any kind.

---

## 14. Change log

| Date | Change |
|------|--------|
| 2026-12-27 | v1 frozen for front-end work: auth, categories, products, cart, orders, payments, system endpoints |
