# Security review

A written review of what this API protects, how, and where it does not. Every row names the
file and line that carries the control, so a reviewer can check the claim instead of trusting
it. Line numbers are for the commit this file shipped with; the code is the authority if they
drift.

Scope: the API in this repository. Out of scope: the hosting provider's network, the Angular
client, and anything behind a provider login.

Statuses: **covered** (a control exists and a test or the code path proves it) · **accepted**
(the risk is known, bounded, and we chose to live with it) · **open** (not addressed yet).

---

## 1. Authentication and tokens

| Item | Status | Where | Notes |
|------|--------|-------|-------|
| Access token is a signed JWT, 15 minutes | covered | `src/FreshCart.Infrastructure/Security/TokenService.cs` (`CreateAccessToken`), `JwtOptions.AccessTokenMinutes` | Short life bounds the damage of a leaked access token. |
| Signing key length enforced; production refuses to start without one | covered | `JwtAuthenticationExtensions.cs:33-47` | Below `JwtOptions.MinimumSigningKeyLength`, development and test get an ephemeral random key (tokens die with the process); `Production` throws. |
| Refresh tokens stored only as SHA-256 hashes | covered | `src/FreshCart.Domain/RefreshToken.cs:10`, `TokenService.HashRefreshToken` | A database dump does not yield usable refresh tokens. |
| Refresh tokens are single-use and rotate | covered | `AuthService.RefreshAsync`, `RefreshToken.Revoke(now, replacementId)` | The presented token is revoked and its replacement recorded in the same save. Replay of the old token finds nothing active → `401 invalid-token`. |
| Logout revokes the presented refresh token | covered | `AuthEndpoints.cs:93`, `AuthService` | Access tokens are not revocable before expiry — that is the cost of stateless JWTs, accepted, and bounded by the 15-minute life. |
| Reuse of a rotated token revokes the whole token family | covered | `RefreshToken.FamilyId`, `AuthService.RefreshAsync` (`RevokeFamilyAsync` on reuse), migration `RefreshTokenFamilies` | Every login starts a family; rotation keeps the family. If a token that was already rotated away comes back, every active token in that chain is revoked, so a thief who replays a stolen token loses access at the same moment the real user is asked to log in again. This is the standard refresh-token-reuse detection, and it is what makes the rotation more than cosmetic. |
| Logout ends the whole session, not just the presented token | covered | `AuthService.LogoutAsync` → `RevokeFamilyAsync` | Every active token in the chain is revoked, so a token captured earlier in the session is dead too. |
| Password hashing | covered | `src/FreshCart.Infrastructure/Security/PasswordHashing.cs` | Per-password salt, work factor in one place. |
| Login does not reveal whether an email exists | covered | `AuthService.LoginAsync` | One code (`invalid-credentials`) and one message for both cases. |

## 2. Authorization, endpoint by endpoint

Every route is listed with the guard that protects it. A missing guard would be a finding; there
are none — the anonymous routes are exactly the catalogue reads and the auth endpoints.

| Route | Guard | Where |
|-------|-------|-------|
| `POST /api/v1/auth/register` | anonymous + rate limited | `AuthEndpoints.cs:14`, `:36` |
| `POST /api/v1/auth/login` | anonymous + rate limited | `AuthEndpoints.cs:41`, `:63` |
| `POST /api/v1/auth/refresh` | anonymous (the token *is* the credential) | `AuthEndpoints.cs:68` |
| `POST /api/v1/auth/logout` | anonymous (revokes the presented token) | `AuthEndpoints.cs:93` |
| `GET /api/v1/auth/me` | `RequireAuthorization()` | `AuthEndpoints.cs:105`, `:125` |
| `GET /api/v1/categories`, `/categories/{id}` | anonymous (public catalogue) | `CatalogEndpoints.cs:33`, `:39` |
| `POST/PUT/DELETE /api/v1/categories/**` | `RequireRole("Admin")` | `CatalogEndpoints.cs:69`, `:91`, `:108` |
| `GET /api/v1/products`, `/products/{id}`, `/products/slug/{slug}` | anonymous (public catalogue) | `CatalogEndpoints.cs:117`, `:150`, `:161` |
| `POST/PUT/PATCH stock/DELETE /api/v1/products/**` | `RequireRole("Admin")` | `CatalogEndpoints.cs:190`, `:212`, `:233`, `:245` |
| `/api/v1/cart/**` (all five) | `RequireAuthorization()` on the group | `CartEndpoints.cs:11` |
| `/api/v1/orders/**` | `RequireAuthorization()` on the group | `OrderEndpoints.cs:14` |
| `PATCH /api/v1/orders/{id}/status` | group auth **+** `RequireRole("Admin")` | `OrderEndpoints.cs:131` |
| `/api/v1/payments/**` | `RequireAuthorization()` on the group | `PaymentEndpoints.cs:13` |
| `GET /health/live`, `/health/ready` | anonymous by design (probes) | `HealthEndpoints.cs:9`, `:17` |

Role checks depend on the claim contract: `MapInboundClaims = false` with `RoleClaimType = "role"`
(`JwtAuthenticationExtensions.cs:60-78`, architecture D16). This was a real bug — the default
inbound mapping rewrote `role` to the long WS-Federation URI, so `RequireRole("Admin")` matched
nothing and every admin request got `403`. It is pinned by `AdminAuthorizationTests` and by
`Every_admin_endpoint_accepts_an_admin_and_rejects_a_customer`, which asserts a **success** for
an admin and a `403` for a customer on all eight admin routes. A negative-only suite would not
have caught it.

## 3. Object ownership (IDOR)

| Item | Status | Where |
|------|--------|-------|
| An order belonging to someone else is `404`, never `403` | covered | `OrderService.GetAsync` / `ListAsync` filter on `UserId`; `ApiIntegrationTests.Another_customers_order_is_404_not_403` asserts it for read, cancel and payment |
| `GET /orders?all=true` is admin-only, and a customer asking for it silently gets their own list | covered | `OrderEndpoints.cs:60-63` (`all == true && http.User.IsAdmin()`) |
| Cart is always the caller's: no `cartId` in any route | covered | `CartEndpoints.cs`, `CartService` (looks the cart up by `UserId`) |
| Payment confirm/get only touch a payment on the caller's own order | covered | `PaymentService.ConfirmAsync` (loads the order with `UserId == userId`), `GetLatestAsync` |
| Cancelling someone else's order | covered | `OrderEndpoints.cs:87` → `OrderService` ownership filter |

## 4. Rate limiting

| Item | Status | Where |
|------|--------|-------|
| Register, login, refresh and logout limited to 10 requests/minute per client address | covered | `RateLimitingExtensions.cs:18-30`, applied at `AuthEndpoints.cs:36`, `:63`, `:90`, `:104` |
| Limit read per request, so a test host or a later configuration source can change it | covered | `RateLimitingExtensions.cs:26-29` |
| Rejection is `429` with `Retry-After` | covered | `RateLimitingExtensions.cs:33-37` |
| `refresh` and `logout` are rate limited too | covered | `AuthEndpoints.cs:90`, `:104` | They were the only unauthenticated endpoints without a limit; each request costs a hash and a lookup, cheap per call and expensive in bulk. |
| The client address is restored from `X-Forwarded-For`, for named proxies only | covered | `Program.cs:59-79` (`ForwardedHeadersOptions`, `ForwardLimit = 1`, `KnownProxies` from `Proxy:KnownProxies`), `Program.cs:81` (`UseForwardedHeaders()` first in the pipeline), partition key at `RateLimitingExtensions.cs:20` | Defaults are cleared deliberately: with no configured proxy the header is **ignored**, so a client cannot spoof its address to escape the limiter. Trusting the header is only safe while the API is reachable **exclusively** through that proxy — if the process is directly reachable, a caller can send the header itself. That is a deployment property, checked in §9. |
| No per-account limit | accepted | — | A distributed credential-stuffing attempt from many addresses is not slowed by an IP bucket. Bounded by password hashing cost and by having no high-value accounts in a sandbox. |

## 5. Error responses and logs

| Item | Status | Where |
|------|--------|-------|
| Every error is RFC 7807 with a stable `code` and a `traceId`, and a generic `detail` | covered | `Common/Problems.cs`, `Common/GlobalExceptionHandler.cs:39-70` |
| Unhandled exceptions return a generic message; the stack trace and SQL text stay in the log | covered | `GlobalExceptionHandler.cs:39-56` |
| A malformed body is `400`, not `500` | covered | `GlobalExceptionHandler.cs:22-37` |
| 401 and 403 carry the same problem shape | covered | `JwtAuthenticationExtensions.WriteProblemAsync` |
| Readiness exposes check names, statuses and durations | covered | `HealthEndpoints.cs:30-45` | No connection strings or host names: `DatabaseHealthCheck` returns a fixed sentence and keeps the exception for the log. |
| Request bodies, passwords and tokens are never logged | covered | grep for `Log*` across `src/`: only correlation id, seeder progress, and the exception handler log the exception object. |
| Correlation id is echoed in the header and in `traceId` | covered | `CorrelationIdMiddleware.cs:33` | This is what makes a user screenshot matchable to a log line. |

## 6. CORS

| Item | Status | Where |
|------|--------|-------|
| Origins are an explicit allow-list from configuration, defaulting to `http://localhost:4200` | covered | `Common/CorsPolicies.cs:12-22` |
| No `AllowCredentials` | covered | same | The API authenticates with a bearer header, not a cookie, so there is no ambient credential for a cross-site request to ride. |
| `AllowAnyHeader` / `AllowAnyMethod` within the allow-list | accepted | same | Required by the client's interceptor and by the sandbox header; harmless because the origin list is explicit. |

## 7. Secrets and configuration

| Item | Status | Where |
|------|--------|-------|
| No secret in the repository: `appsettings.json` carries empty strings for `Jwt:SigningKey`, `Seed:AdminPassword` | covered | `src/FreshCart.Api/appsettings.json:12`, `:25`; `.env.example` documents names only |
| Secrets come from environment variables in every hosted environment | covered | `.env.example`, `README.md` |
| The JWT signing key must be at least `MinimumSigningKeyLength` and production refuses to boot otherwise | covered | `JwtAuthenticationExtensions.cs:33-47` |
| The database connection string is never written to a response body or a log | covered | `DatabaseHealthCheck`, `GlobalExceptionHandler` |
| Sandbox payment secret compared with `StringComparison.Ordinal` (not constant time) | accepted | `PaymentService.ConfirmAsync:62-66` | A timing side channel on a sandbox secret that guards no money is not worth a dependency; the secret is also configurable and absent by default. |
| Admin seed password is optional and only used when explicitly configured | covered | `DatabaseSeeder.cs:43-55` |

## 8. Payments

| Item | Status | Where |
|------|--------|-------|
| No payment provider is called; no card data is accepted, stored or logged | covered | `PaymentService`, `PaymentEndpoints` — the only inputs are `outcome` and the sandbox header |
| The amount is always the order total, never taken from the request | covered | `PaymentService.CreateIntentAsync` |
| A payment can settle once; a second confirm is `409 payment-already-settled` | covered | `PaymentService.ConfirmAsync`, integration test `A_sandbox_payment_marks_the_order_paid_and_settles_once` |
| The sandbox is labelled as such everywhere a human reads it | covered | endpoint tag `Payments (sandbox)`, `docs/api-contract.md` §8, README |

## 9. Transport and hosting (decided at deploy time, not here)

These are deliberately left to the deployment step, and each one is a question with an answer,
not a hope:

1. **TLS only.** The provider terminates TLS; the app must not also redirect behind the proxy in
   a way that breaks health probes.
2. **Forwarded headers.** `Proxy:KnownProxies` must list the provider's proxy addresses, and the
   API must not be reachable except through it (§4). With an empty list the header is ignored and
   the limiter partitions on the proxy address - coarse, never unsafe.
3. **Database exposure.** The demo database must accept connections only from the API, not from
   the internet, and its credentials live in the provider's environment variables.
4. **The seeded demo admin.** A public demo with a known admin password is a deliberate choice for
   a portfolio piece; it must be a demo database with no real data, and the README must say so.

## 10. What the tests prove

| Claim | Test |
|-------|------|
| A valid admin token passes a role check; a customer token does not | `AdminAuthorizationTests.An_admin_token_passes_the_role_check_and_a_customer_token_does_not` |
| The bearer handler keeps short claim names | `AdminAuthorizationTests.The_bearer_handler_keeps_the_short_claim_names_the_tokens_are_written_with` |
| All eight admin routes: admin succeeds, customer gets `403 forbidden` with the documented body | `ApiIntegrationTests.Every_admin_endpoint_accepts_an_admin_and_rejects_a_customer` |
| Refresh tokens are random and stored only as a hash | `AuthTests.Refresh_tokens_are_random_and_stored_only_as_a_stable_hash` |
| Replaying a rotated token kills the whole family, including the newest token | `ApiIntegrationTests.Reusing_a_rotated_token_kills_the_whole_family` |
| Logout revokes every token in the session chain | `ApiIntegrationTests.Logout_ends_the_whole_session` |
| A stranger gets `404` on another customer's order, cancel and payment | `ApiIntegrationTests.Another_customers_order_is_404_not_403` |
| The whole journey ends with a paid order | `ApiIntegrationTests.The_whole_customer_journey_ends_with_a_paid_order` |
| A customer cannot use the admin status endpoint | `ApiIntegrationTests.A_customer_cannot_use_the_admin_status_endpoint` |
| The rate limiter runs before the endpoint | `RateLimitTests.The_third_login_attempt_inside_a_minute_is_rejected` |
| Checkout cannot oversell the last unit under a race | `ApiIntegrationTests.Two_customers_racing_for_the_last_unit_never_both_win` |
| Checkout is idempotent | `ApiIntegrationTests.The_same_idempotency_key_never_creates_a_second_order` |

## 11. Open gaps this review found

Ordered by what a reviewer should fix first. Each is small; none is a live incident.

1. **Rate limiting is per client address, with no per-account fallback** (§4). A distributed
   attempt from many addresses is not slowed. Accepted for a sandbox; a per-account key on login
   would close it.

Closed since the first draft of this review: the cross-customer `404` test
(`Another_customers_order_is_404_not_403`), refresh-token reuse detection with family revocation
(`Reusing_a_rotated_token_kills_the_whole_family`), session-wide logout
(`Logout_ends_the_whole_session`), the missing rate limit on `refresh` and `logout`, and
forwarded-header handling in code rather than in a deployment note.
---

## Re-review — 2026-12-31

A second pass, run against the commit that also turned the pipeline green. What was actually
executed, so the claims below can be repeated:

```
git ls-files | grep -E '\.env$|appsettings\.Production|\.pfx|\.key'   # nothing tracked
grep -rnE '(Password|Secret|SigningKey|ApiKey)\s*[:=]\s*"[^"]{8,}"' src tests
dotnet list package --vulnerable --include-transitive                  # no vulnerable packages
grep -rn 'RequireAuthorization|AllowAnonymous' src/**/Endpoints/*.cs
```

| Check | Result |
|-------|--------|
| Secrets in the repository | None. `.env` and `.env.*` are ignored; every setting has an empty or placeholder value in `appsettings.json` and a documented name in `.env.example`. The only literal secrets in the tree are test fixtures (`unit-test-signing-key-…`, `integration-sandbox-secret`), which never reach a deployment. |
| Known-vulnerable dependencies | None, in any project of the solution, transitive packages included. |
| Authorization coverage | Every mutating route carries `RequireAuthorization` at group level; the anonymous surface is the auth endpoints, the public catalogue reads and health. The admin matrix test calls every admin route twice — once with an admin token (must succeed) and once with a customer token (must be `403`). |
| CORS | Locked to `Cors:AllowedOrigins` from configuration, no wildcard, no `AllowAnyOrigin`. |
| Token validation | Issuer, audience and signing key are all validated; the signing key has an enforced minimum length and production refuses to start without one. |
| Sandbox secret | **Fixed in this pass.** It was compared with `string.Equals(..., Ordinal)`, which short-circuits on the first differing byte and so leaks a prefix guess one request at a time; it now uses `CryptographicOperations.FixedTimeEquals`. When the secret is not configured the endpoints are unavailable rather than open. |
| Build output | `bin/` and `obj/` are not tracked. |
| Container | The runtime image runs as a non-root user and declares a `HEALTHCHECK`. This pass fixed the user creation, which had been aborting the image build because the .NET 11 base image already ships that user. |

**Also fixed in this pass.** `AdminAuthorizationTests` — the test that pins the claim contract the
admin policy depends on — carried no `Category` trait, so the CI filter never ran it. It does now;
the CI unit run went from 37 to 39 tests.

**Open gap found in this pass.** Authorization is enforced per route group, and there is no
deny-by-default fallback policy. A route added later without `.RequireAuthorization()` would be
anonymous and nothing would say so. The fix is a one-line fallback policy plus `.AllowAnonymous()`
on the deliberately public routes — not applied here, because it changes the default for every
route at once and this pass was scoped to not change behaviour. It is recorded here so the next
person adds it on purpose rather than by accident.
