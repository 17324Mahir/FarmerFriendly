# Rafayet Marketplace handoff

This change prepares the Marketplace backend for HarvestBridge: farmer listings, buyer requests, the Sales planning adapter, and stock allocation/custody ports. The API uses the existing Identity session, CSRF handling, command runner, and JSON conventions. Source code is organized in DataAccess, BusinessLogic, and Presentation/Api.

## Available workflows

| Workflow | Implementation |
| --- | --- |
| Publish a lot | Farmer identity and cooperative come from the session. The builder validates active crop/grade, positive initial stock, price, payment term, and pickup window. |
| Browse the catalogue | Only Published lots with positive unallocated grams appear. Results use pickup start then lot ID, at most 50 per page. Pickup directions and packing notes stay out of public responses. |
| Read farmer history | The owning farmer sees published, sold-out, and withdrawn lots, including item ETags. |
| Edit a lot | The owner supplies the complete editable form and current If-Match. Zero stock is allowed. Commercial changes raise OfferRevision; a stock-only edit does not. |
| Withdraw a lot | Withdrawal is terminal for that publication. The hidden unallocated balance and existing references remain. |
| Submit a request | A buyer can request more grams than any suggested lot currently has. Preferred sources express interest; submission reserves no stock. |
| Amend or cancel a request | Only the owning buyer can change an Open request with a matching ETag. The commercial revision increases. Reference replacement is atomic. |
| Claim a request | The existing Sales claim endpoint uses the real ISalesMarketplace adapter. Assignment changes rowversion without changing commercial Revision or stock. |
| Confirm an accepted order | Marketplace aggregates all accepted source lines under request/lot locks, deducts available grams, records allocations, and fulfils requests in Sales' shared transaction. |
| Release or return stock | Recorded grams restore at most once. Withdrawn lots remain hidden and fulfilled requests retain their history. Physical returns require the Logistics evidence adapter. |

## HTTP routes

All paths begin with `/api/v1`.

| Method | Path | Access |
| --- | --- | --- |
| GET | `/lots` | Public catalogue |
| POST | `/lots` | Farmer |
| GET | `/lots/{lotId}` | Public visible summary, or full owner view for its farmer |
| GET | `/farmers/{farmerId}/lots` | Owning farmer |
| GET | `/farmers/{farmerId}/lots/{lotId}` | Owning farmer and matching parent |
| PATCH | `/lots/{lotId}` | Owning farmer |
| PATCH | `/farmers/{farmerId}/lots/{lotId}` | Owning farmer and matching parent |
| POST | `/lots/{lotId}/withdraw` | Owning farmer |
| POST | `/farmers/{farmerId}/lots/{lotId}/withdraw` | Owning farmer and matching parent |
| GET | `/requests` | Buyer's own history, or coordinator queue/assigned summaries |
| POST | `/requests` | Buyer |
| GET | `/requests/{requestId}` | Owning buyer or assigned coordinator |
| GET | `/buyers/{buyerId}/requests` | Owning buyer |
| GET | `/buyers/{buyerId}/requests/{requestId}` | Owning buyer or assigned coordinator, with matching parent |
| PATCH | `/requests/{requestId}` | Owning buyer, Open request |
| PATCH | `/buyers/{buyerId}/requests/{requestId}` | Owning buyer, matching parent, Open request |
| POST | `/requests/{requestId}/cancel` | Owning buyer, Open request |
| POST | `/buyers/{buyerId}/requests/{requestId}/cancel` | Owning buyer, matching parent, Open request |
| POST | `/requests/{requestId}/claim` | Existing Sales endpoint for a coordinator |

Create, withdraw, cancel, and claim submissions require a nonempty UUID `Idempotency-Key`. PATCH accepts an optional key. Owner changes and claims require the exact quoted ETag in `If-Match`. Browser mutations also use the host's `X-CSRF-TOKEN` and authenticated session cookie.

Missing If-Match returns 428; a stale value returns 412. Lifecycle conflicts return 409. Missing authentication returns 401, denied access returns 403, and missing resources or mismatched linked parents return 404. An identical authorized keyed replay returns the saved response without performing another mutation.

## Wire values and pagination

Domain IDs and whole grams are JSON digit strings, for example `"lotId": "1"` and `"availableG": "400000"`. Money and percentages use two-place decimal strings, such as `"80.00"`. Identity user IDs, including `assignedCoordinatorId`, remain JSON numbers or null.

Pickup and delivery instants have an explicit timezone and normalize to UTC milliseconds. Storage dates use `YYYY-MM-DD` without timezone conversion, retaining the Asia/Dhaka business calendar date. StorageFrom is inclusive and StorageUntil is exclusive; supply both dates in increasing order or omit both.

List responses have `{ "items": [], "nextCursor": null }`. Pass a returned cursor unchanged to the same list with the same filters. The catalogue supports `cropId`, `gradeId`, `pickupFromUtc`, and `pickupUntilUtc`. Its timestamp filters select overlapping pickup windows. Owner and request lists use ascending resource IDs.

Public lot data is mapped into an actual LotSummaryDto. Coordinator queues use RequestSummaryDto; request destination, storage dates, and suggested-source details require ownership or assignment. Historical preferred references remain readable through an authorized request after their lot is withdrawn.

## Database and team integration

The code uses the shared SQL Server configuration, `ConnectionStrings:HarvestBridge`, from the existing host. Local User Secrets hold the connection string. Nothing in this change creates credentials or replaces the agreed SSH connection setup.

Mahir owns the shared migration sequence. A reviewed migration must include the Marketplace tables and the new LotAllocations mapping before these endpoints run against the shared database. The model seeds Tomatoes; a matching active Grade must also exist in the team database before the live publishing demo. The test fixtures create their own synthetic crops and grades. This delivery does not establish that the shared schema or reference data has already been installed.

Sales planning can use the real request/lot adapter after dependency registration. Full plan confirmation also requires the existing Logistics planning and allocation contracts to be implemented and registered by their owner. The focused allocation fixture substitutes Logistics only inside tests.

Ahnaf supplies `IMarketplaceCustodyEvidence` from durable verified physical records and calls the Marketplace custody port in the existing command transaction. The full lock/write/finalization sequence is in [marketplace-allocation.md](marketplace-allocation.md). The production registration intentionally leaves that evidence adapter to Logistics; without it, custody mutations return `503 module_unavailable`.

Cross-module Sales foreign keys and the generated EF migration/snapshot must be reviewed together by the shared schema owner. This change adds the Marketplace-owned allocation relationships and does not guess changes to another module's migration history.

## Validation to run on the developer machine

The source and tests in this delivery were prepared without a .NET SDK in the assistant workspace. They have received source review; a successful build, passing tests, live database connectivity, and portal operation have not been verified here.

Use the repository's pinned .NET SDK and restored tool versions. After all source and registration files are applied, run:

```sh
dotnet build HarvestBridge.slnx --no-restore
dotnet test HarvestBridge.slnx --no-restore --filter FullyQualifiedName~Marketplace
dotnet test HarvestBridge.slnx --no-restore
```

The new HTTP tests use the real Marketplace services through the host with isolated SQLite data. They cover public privacy, ownership and linked parents, input validation, retries, ETags, publication history, request stock invariance, pagination, and the existing Sales claim route. The allocation tests cover accepted-source validation, combined stock demand, rollback, once-only release, and verified whole-line custody transitions.

The optional SQL Server test uses `HARVESTBRIDGE_TEST_SQLSERVER` and the existing generated-schema isolation harness. Configure it only for a disposable test user database. Without that variable it is skipped, so a green default test run does not establish SQL Server race behavior. The test races two plans for one lot and checks stale farmer rowversion rejection; it does not replace a full live portal acceptance run.

## Finish the work in the Rafayet branch

Apply one file, run its indicated build or focused test, commit that exact path, and push `origin Rafayet`. Once the complete suite passes, record the actual results in the PR, alongside any skipped SQL/other opt-in checks. Coordinate the migration and Logistics handoff before claiming the complete team workflow is ready for the shared database.