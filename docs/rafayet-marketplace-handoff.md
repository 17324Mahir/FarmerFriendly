# Rafayet Marketplace handoff

This change prepares the Marketplace backend for FarmerFriendly: farmer listings, buyer requests, the Sales planning adapter, and stock allocation/custody ports. The API uses the existing Identity session, CSRF handling, command runner, and JSON conventions. Source code is organized in DataAccess, BusinessLogic, and Presentation/Api.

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

The [Marketplace migration](../DataAccess/Migrations/20261219130342_Marketplace.cs) follows Settlement. It creates all six market tables and seeds active Tomatoes (crop ID `1`) and grade A (grade ID `2`). Inventory and requests start empty. Use those two IDs when publishing the first lot.

Sales PlanRequests and Orders reference Requests. QuoteLines reference Lots and the quoted crop and grade pair. Each LotAllocation points to one existing OrderLine using its primary key. All these links preserve history with `NO ACTION`. On a database that already has Sales rows, reconcile any missing Marketplace parents before upgrading. The migration rejects orphan references.

The host registers `ISalesMarketplace`, `IMarketplaceOrderAllocation` and `IMarketplaceCustody`. Stock that could be released or returned must retain its original crop and grade. A farmer edit that would misclassify returned produce or overflow the available grams returns HTTP 409 with `allocation_conflict`.

## Logistics handoff

Ahnaf supplies `ISalesLogistics` and `ILogisticsOrderAllocation` for live shipment planning and confirmation. For pickup and physical returns he must also provide `IMarketplaceCustodyEvidence` from verified records and call Marketplace in the same transaction. See the [lock and write sequence](marketplace-allocation.md). The API returns `503 module_unavailable` when a required adapter is absent. Test adapters stay in the integration test project.

## Verification

Use the pinned .NET SDK from the repository root.

```sh
dotnet tool restore
dotnet restore HarvestBridge.slnx
dotnet build HarvestBridge.slnx -c Release --no-restore
dotnet test HarvestBridge.slnx -c Release --no-build
dotnet ef migrations has-pending-model-changes --project DataAccess --startup-project Presentation/Api/HarvestBridge.csproj
```

The default SQLite suite exercises Marketplace, Sales and Settlement with synthetic records. Enable [disposable SQL Server databases and Newman](postman/README.md#automated-evidence) for the migration, contention and exported collection checks. Never point test settings at the shared course database.
