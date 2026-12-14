# API and module contracts

Use these contracts on the `Mahir` branch. The module guides specify their own routes and tables. This page defines the common wire format, Sales endpoints and calls between modules. Start with the [team quick start](team-workflow.md#quick-start) if you’re setting up a feature branch.

## HTTP conventions

* All routes below are relative to `/api/v1`, on the portal’s HTTPS origin. Send JSON in camelCase. Serialize SQL `bigint` identifiers and whole-gram quantities as digit strings, BDT and percentages as exact decimal strings, and Identity integer IDs and crate counts as JSON numbers. Use UTC RFC 3339 instants ending in Z and `YYYY-MM-DD` for business dates. An empty optional collection is `[]`.
* Authentication uses Mahir’s Identity cookie. Send `X-CSRF-TOKEN` from the bootstrap response on unsafe HTTP methods. The API obtains actor, cooperative and role from the session. Calculate prices server-side and reject attempts to supply server-owned ownership, approval or receipt fields.
* A mutable resource returns a quoted, opaque ETag made from its SQL Server rowversion. PATCH, replacement of an existing resource and version-sensitive commands require `If-Match`. A missing required precondition yields 428, an old one yields 412. An insert-only, uniquely keyed action such as quote acceptance pins its immutable version in the route or payload. New bay-day creation via PUT uses `If-None-Match: *`.
* Send a UUID `Idempotency-Key` on business POSTs that create or transition commercial records. Persist the success result in the command transaction. Use the natural key as an additional guard where specified (payment reference, receipt order, quote version, line milestone). For GPS use the per-session sample UUID. Login and session bootstrap use their own Identity/session semantics. Check access before replay. An authorized identical replay returns the original resource IDs. For confirmation, return 201 on first commit and 200 on replay. Reusing a key with different normalized business input, target or operation returns 409. A failed validation or rolled-back command consumes no key.
* Use 400 for malformed fields and validation failures, 401 for unsigned protected calls, 403 for denied resource access, 404 for missing resources and 409 for a domain conflict such as `quote_superseded`, `stock_unavailable`, `trip_capacity`, `storage_capacity`, `advance_required` or `idempotency_conflict`. The host uses 503 for temporary writer unavailability and `module_unavailable` for an adapter that has yet to be registered. Errors use `application/problem+json` with `type`, `title`, `status`, stable `code`, `traceId` and optional validation errors. Limit returned resource details to those the caller may see.
* Collections return `{ "items": [], "nextCursor": null }` with stable ordering and an opaque continuation cursor. The catalogue returns up to 50 rows per page. Only commercial participants with the relevant scope see private versions, evidence or milestones.

## Accounts and coordinator endpoints

| Method and path | Caller, input and checks | Success contract |
| --- | --- | --- |
| `GET /auth/session` | Anonymous or signed in. Bootstrap a same-origin session and request token. | 200 with `authenticated`, `csrfToken` and optional `user` containing `id,displayName,role`. Disable caching. |
| `POST /auth/register`, `POST /auth/login`, `POST /auth/logout` | Register with display name, email, password and public participant role. Login with email/password. Logout invalidates the current browser session. | 201 on registration, 200 on login with cookie, 204 on logout. Reload session/token after a change. |
| `GET /admin/participants`, `POST /admin/participants` | Admin lists non-admin accounts in their cooperative. Pass the previous `nextCursor` as `cursor` for the next page. Create a Coordinator with `displayName,email,password`. | 200 with a page or 201 with the new `id,displayName,email,role,isActive` summary. |
| `PATCH /admin/participants/{id}` | Admin sets `isActive` for a non-admin account in their cooperative. | 200 with the updated summary. Repeating the same state is safe. Changing the state invalidates prior sessions. |
| `POST /requests/{id}/claim` | Coordinator claims an unassigned open request using its ETag. Set AssignedCoordinatorId to the caller. The unassigned work queue returns a summary and item ETag for the claim. Existing assignments are protected. | 200 with request ID, revision, coordinator ID and new ETag. |
| `POST /plans`, `GET /plans`, `GET /plans/{id}` | Assigned trip coordinator creates a draft with `tripId,requestIds`. Require at least one distinct open request assigned to that coordinator. List the caller’s assigned plans or read one plan workspace. | 201 with draft ID/ETag or 200 with members, current round and each buyer’s acceptance status. |
| `PATCH /plans/{id}` | Assigned coordinator replaces draft membership or trip using `If-Match`. Validate new assignments. When editing a quoted plan, return it to Draft and invalidate the current round for confirmation. | 200 with draft and new ETag. Keep earlier versions for history. |
| `POST /plans/{id}/quote-rounds` | Assigned coordinator submits ETag, `fareOfferId` and source proposals per request. Each proposal gives lot ID, net/gross grams, crates and optional bay-day IDs/fees. Price produce from the published lot and freight from the approved fare offer. Validate quoted storage fees and record them for buyer consent. | 201 with numbered round, per-request quoteVersionIds and updated plan ETag. Replacement rounds require fresh acceptance by all buyers. |
| `GET /requests/{id}/quotes`, `GET /quote-versions/{id}` | Request owner or assigned coordinator. Verify request ownership on every line. | 200 with that buyer’s farmer and lot per line, grams, price, term, advance %, freight, storage, totals, due now, expected delivery balance, version and acceptance. |
| `POST /quote-versions/{id}/accept` | Owning buyer supplies consent for the displayed immutable version. Check the request is open and current and the version belongs to the active plan round. | 201 with accepted version and time, or 200 for the same consent. A new revision requires a new acceptance. |
| `POST /plans/{id}/confirm` | Assigned coordinator supplies `round`, plan ETag and command key. Revalidate all memberships, acceptances and capacity. | 201 with `planId,round,orders[{requestId,orderId}]`. Reuse the key after a lost response. |
| `POST /plans/{id}/cancel` | Assigned coordinator supplies `reason`, ETag and command key. Run custody-aware cancellation on the whole plan. | 200 with state, released amounts and outstanding custody IDs. A dispatched plan returns 409 and stays available for resolution. |
| `POST /plans/{id}/resolutions` | Assigned coordinator provides reason and action taken for a post-dispatch conflict or unresolved custody. Require ETag, key and relevant evidence. Never release physical custody from a note. | 201 with append-only plan event. Settlement and returns follow their owning workflows. |
| `GET /orders`, `GET /orders/{id}`, `GET /orders/{id}/milestones` | Each buyer reads their own orders. Each coordinator reads orders from their assigned plans. Scope the full projection to the authorized order ID. | Confirmed snapshots and per-line milestone/time. Show storage only when booked. Exclude GPS and other buyers from these DTOs. |

For the six §3 actions, support both direct and linked access paths through the same commands and policies. A linked path loads **both** identifiers and verifies the relationship before calling the direct handler. Exercise the actual routes in the HTTP tests.

| Protected action | Direct path | Additional linked path |
| --- | --- | --- |
| Edit or withdraw a listing | `PATCH /lots/{l}`, `POST /lots/{l}/withdraw` | `PATCH /farmers/{f}/lots/{l}`, `POST /farmers/{f}/lots/{l}/withdraw` from the farmer’s profile. Verify that user f owns lot l and matches the actor. |
| Read, amend or cancel a request | `GET` / `PATCH /requests/{r}`, `POST /requests/{r}/cancel` | `GET` / `PATCH /buyers/{b}/requests/{r}`, `POST /buyers/{b}/requests/{r}/cancel` from buyer history. Verify request r belongs to buyer b, then authorize the requested action. |
| Accept a quote | `POST /quote-versions/{q}/accept` | `POST /requests/{r}/quote-versions/{q}/accept` after verifying the quote belongs to that request and its buyer. |

Use the same authorization and response projection for both routes. The linked route additionally verifies the parent-child relationship. Test a valid related ID pair with the wrong caller, and a mismatched pair with an otherwise authorized caller.

## Quote a shared truck

This example sends the Appendix A load to `POST /plans/31/quote-rounds`. Requests 101 and 102 belong to different buyers. Bay-day 71 provides the second buyer’s overnight storage. The coordinator supplies physical quantities and agreed storage fees. The API loads lot terms and the approved fare, calculates the freight split, and returns a separate quote version for each buyer.

```json
{
  "fareOfferId": "52",
  "requests": [
    {
      "requestId": "101",
      "lines": [
        { "lotId": "11", "netG": "200000", "grossG": "220000", "crates": 10, "storageDays": [] },
        { "lotId": "12", "netG": "150000", "grossG": "164000", "crates": 7, "storageDays": [] },
        { "lotId": "13", "netG": "150000", "grossG": "166000", "crates": 8, "storageDays": [] }
      ]
    },
    {
      "requestId": "102",
      "lines": [
        { "lotId": "11", "netG": "200000", "grossG": "220000", "crates": 10, "storageDays": [{ "bayDayId": "71", "feeBdt": "200.00" }] },
        { "lotId": "12", "netG": "100000", "grossG": "110000", "crates": 5, "storageDays": [{ "bayDayId": "71", "feeBdt": "100.00" }] }
      ]
    }
  ]
}
```

Each booked day in this pilot takes the line’s full gross grams and crate positions. With a BDT 4,000 fare, the quote for request 101 shows BDT 5,250 due after confirmation. The quote for request 102 shows BDT 3,000 due after confirmation and BDT 300 in storage payable at delivery. The API derives each buyer from the request owner.

## Example at the confirmation boundary

Given plan 31 at round 2 with buyers’ current acceptances, the coordinator sends `POST /api/v1/plans/31/confirm` with the session cookie, CSRF token, the ETag from the plan, and `Idempotency-Key: 0f30d9d1-69ab-4f36-a985-92a8be434774`. The body and successful response are shown in order. IDs are illustrative.

```json
{ "round": 2 }
```

```json
{
  "planId": "31",
  "round": 2,
  "orders": [
    { "requestId": "101", "orderId": "701" },
    { "requestId": "102", "orderId": "702" }
  ]
}
```

If the second buyer’s storage is unavailable, return 409 with code `storage_capacity`. Neither order is committed. For a timeout after commit, replaying the same key, target and body yields the two IDs above. An unrelated actor cannot obtain them by presenting the same key.

## In-process integration

Business services use `ICommandRunner` from `HarvestBridge.DAL.Repositories` for transactional commands. Call `RunAsync` with the authenticated actor, a stable operation name such as `logistics.dispatch`, the target ID, the submission UUID, and the normalized request DTO. A collection create uses a null target. All modules share the cooperative’s submission keys. [Runner contract](../DataAccess/Repositories/CommandRunner.cs)

Supply two callbacks. The authorization callback reads the current owner or assignment and throws `CommandException` on denial. It runs on every attempt, including replay. The execution callback checks the precondition and domain rules, applies writes and returns a successful `CommandResponse` with the response body and optional row version. Throw `CommandException` for a business rejection so all writes roll back and the key stays available.

Each callback receives the same `CommandScope` for that attempt. Use `scope.Db` for queries and writes and resolve collaborators through `scope.Services` so they share its transaction. Pass that context into nested module operations. The runner owns the final save and commit. A retry opens a fresh scope. On replay, the stored response body is a `JsonElement` suitable for returning directly to the client.

| Handoff | Producer → consumer | Required information and effect |
| --- | --- | --- |
| Authenticated actor and policy | Mahir → all | User ID, cooperative ID and role. The handler loads owner, assignment or staff membership and authorizes the resource. |
| Quote inputs | Rafayet, Ahnaf → Mahir | Request and lot revisions, terms, collection/delivery windows, available stock, trip/offer, per-day capacity and storage profile. Read-only preview before consent. |
| Confirmation | Mahir → Rafayet and Ahnaf | `ICommandRunner` supplies one open context/transaction. Recheck request/lot and logistics facts in the global lock order. After line IDs exist, write allocations, reservations, Fulfilled requests and confirmation in that transaction. |
| Collection | Ahnaf → Chinmay and Rafayet | After taking the plan lock, call `IAdvanceGate.EnsureCollectableAsync(scope, orderLineId, ct)` before recording collection. Keep the custody movement and handling event in that transaction. [Settlement port](../BusinessLogic/Services/Settlement/SettlementContracts.cs) |
| Receiving | Chinmay ↔ Ahnaf | Logistics implements `ISettlementShipmentEvidence.GetDispatchFactsAsync(scope, orderId, ct)` to read actual dispatched grams per line. `AppendReceivedAsync(scope, orderId, lineIds, ct)` records milestones in the receipt transaction. [Settlement port](../BusinessLogic/Services/Settlement/SettlementContracts.cs) |
| Cancellation | Mahir → all three | Release unused rows and keep custody evidence. At final pre-dispatch cancellation, Sales invokes `ISettlementOrders.RecordCancellationAsync(scope, orderId, actor, reason, ct)` for the financial record. Physical releases and refunds retain independent evidence. [Order ports](../BusinessLogic/Services/Sales/Contracts/ModuleOrderContracts.cs) |
| Order reads | Mahir ← module projections | Combine immutable sales lines, buyer-visible milestones and settlement summaries by authorized order ID. Never join tracking into this projection. |

Each owner supplies a small fake of their contract or documented test fixture before the adapter merges. Replace fakes with real adapters for the integration suite. The owner guides define resource-specific payloads, indexes and failure cases. [Marketplace](marketplace.md) · [Logistics](logistics.md) · [Settlement](settlement.md)
