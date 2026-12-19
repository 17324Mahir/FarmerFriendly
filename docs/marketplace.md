# Marketplace | Rafayet

A farmer can publish 400 kg of grade-A tomatoes, change the unsold offer and choose the payment term. A buyer can request 500 kg, optionally naming that post and others. Sending the request leaves all 400 kg available. When the assigned coordinator confirms a plan, **the quantity allocated across all of its lines leaves the catalogue in the same SQL transaction as the orders and transport bookings**.

Rafayet owns the farmer listings, buyer catalogue and requests, the `market` schema, and the allocation adapter. The [portal screens](../Presentation/Portal/src/features/marketplace/Market.tsx) and [Sales claim endpoint](../Presentation/Api/Controllers/Sales/PlanningController.cs) already exist on `Mahir`. The [backend handoff](rafayet-marketplace-handoff.md) lists the registered routes and permissions. Mahir supplies Identity, resource policies and the shared transaction. Ahnaf records physical collection. Settlement uses the confirmed terms.

## Run a Marketplace smoke test

Follow the [developer setup](team-workflow.md). With the Marketplace migration installed, publish a lot as a farmer using crop ID `1` and grade ID `2`. Check the public catalogue, then sign in as a buyer and submit a request for that grade. A coordinator can claim it from the request queue. Confirm the available grams stayed constant and the assigned coordinator can open the delivery details.

### Match the portal payload

The [existing screens](../Presentation/Portal/src/features/marketplace/Market.tsx) already send `availableG`, `pricePerKg`, `paymentTerm`, `advancePercent`, `pickupPoint`, `pickupStartUtc`, `pickupEndUtc` and optional `packingDetails` with crop and grade IDs. A request uses `requestedG`, `destination`, `deliveryStartUtc`, `deliveryEndUtc`, optional `storageFrom` and `storageUntil`, and a `lotIds` array. Wrap list responses in `{ "items": [], "nextCursor": null }`. Return `lotId` or `requestId` as a digit string and `assignedCoordinatorId` as a nullable number in the coordinator queue. Render the existing screens using synthetic sample data through **Explore workspaces**.

## SQL Server tables

Every field below is required unless marked optional. Domain IDs are `bigint`, user and cooperative IDs are `int`. Use `bigint` grams, `datetime2(3)` UTC instants, `date` for Asia/Dhaka storage days, `rowversion` for editable records and `NO ACTION` on history-bearing foreign keys. Store enumerated values in checked `varchar(24)` columns. All `…Id` fields below reference the named parent. The host provides the cooperative from the current user.

| Table and key | Columns and relationships | Checks and access paths |
| --- | --- | --- |
| `market.Crops` (`Id` PK) | `Name nvarchar(80)`, `IsActive bit`. Seed Tomatoes for the demo. | Unique name. Inactive entries remain available for existing records. |
| `market.Grades` (`Id` PK) | `CropId → Crops`, `Code nvarchar(24)`, `IsActive bit`. | Unique `(CropId,Code)` and unique `(CropId,Id)` as a composite FK target. |
| `market.Lots` (`Id` PK) | `CooperativeId → identity.Cooperatives`, `FarmerId → identity.Users`, `CropId,GradeId → Grades(CropId,Id)`, `AvailableG`, `PricePerKg decimal(19,2)`, `PaymentTerm`, optional `AdvancePercent decimal(5,2)`, `PickupPoint nvarchar(240)`, `PickupStartUtc,PickupEndUtc`, optional `PackingDetails nvarchar(240)`, `PublicationState`, `OfferRevision int`, `PublishedAtUtc`, `Version rowversion`. | At creation require positive stock, then `AvailableG >= 0`. Price >= 0, nonblank pickup point, increasing pickup window, positive revision. Publication state `Published` or `Withdrawn`. Term check below. Index active listings by `(CooperativeId,CropId,GradeId,PickupStartUtc,Id)` filtered to published, positive availability. Include `PickupEndUtc,AvailableG,PricePerKg,PaymentTerm`. Index `(FarmerId,Id)` for the grower's listings. |
| `market.Requests` (`Id` PK) | `CooperativeId → identity.Cooperatives`, `BuyerId → identity.Users`, optional `AssignedCoordinatorId → identity.Users`, `CropId,GradeId → Grades(CropId,Id)`, `RequestedG`, `Destination nvarchar(240)`, `DeliveryStartUtc,DeliveryEndUtc`, optional `StorageFrom,StorageUntil date`, `Status`, `Revision int`, `SubmittedAtUtc`, `Version rowversion`. | Positive grams and revision, nonblank destination, start < end. Storage dates both absent or both present with `StorageFrom < StorageUntil`. Index `(BuyerId,Status,Id)` for buyer history and `(CooperativeId,Status,AssignedCoordinatorId,Id)` for the coordinator queue. |
| `market.RequestLotRefs` (PK `RequestId,LotId`) | `RequestId → Requests`, `LotId → Lots`. Zero or more suggested sources per request. | Unique by PK. Add `(LotId,RequestId)` for reverse lookup. Validate same cooperative, crop and grade at submission. A stored reference survives subsequent withdrawal. New references must identify a currently visible post. |
| `market.LotAllocations` (PK `OrderLineId`) | `OrderLineId → sales.OrderLines`, `LotId → Lots`, `AllocatedG bigint`, `State`, `UpdatedAtUtc`. One record per confirmed source line. | Positive grams. States `Reserved, Collected, Released, Returned`. Index `(LotId,State,OrderLineId)`. The adapter checks the lot and grams match that order line's accepted source. Retain closed records for reconciliation. |

`PaymentTerm` admits `CashOnDelivery`, `ProduceAdvance` and `FreightOnlyAdvance`. For `ProduceAdvance`, require a non-null percentage strictly above zero and at most 100. The other two require a null percentage. Use explicit `IS NULL`/`IS NOT NULL` branches in SQL checks for the term and the storage-date pair. SQL Server accepts an unknown result in a CHECK constraint.

`AvailableG` means currently unallocated grams still offered by the farmer, or held off-market after withdrawal. `Published` with zero available displays **Sold out**. A withdrawal removes the entire unallocated remainder from search, preserving its balance and all confirmed lines. Releasing 50 kg back to a withdrawn lot adds 50,000 g to that hidden balance. A farmer editing the quantity enters the new **unallocated remainder**. Only a successful owner edit may replace this field, with an exact `Version` match. Withdrawal is terminal for that publication. Reject further edits to a withdrawn lot. Commercial edits to crop, price, term, grade, pickup or packing increase `OfferRevision`. Allocation edits change the rowversion. A quote stores the commercial revision, and confirmation separately checks the available quantity. Farmer and cooperative ownership are immutable. While an allocation is Reserved or Collected, the farmer must keep its crop and grade and leave enough room for a future return. Violations return HTTP 409 with `allocation_conflict`.

`Status` admits `Open, Fulfilled, Cancelled`. An Open request can be assigned, amended or cancelled. Amendment replaces its references atomically and increments `Revision`. Cancellation also increments `Revision`. Acceptance and confirmation require the Open request revision used to price the quote. One confirmed order consumes the full request and marks it Fulfilled. A cancelled confirmed order retains its original request and order history. A buyer who still needs produce submits a fresh request.

## HTTP surface

All paths start with `/api/v1`. Use Mahir's role and resource policies on both direct and linked resources. Bind the farmer, buyer and cooperative IDs from the authenticated actor. Encode `bigint` IDs and whole grams as JSON strings, and identity user IDs as JSON numbers. Use decimal strings such as `"100.00"` for money and `"30.00"` for an advance percentage. Return `ETag` for owner-editable resources, require `If-Match` for owner changes and return 412 on a stale value. The shared command-key contract applies to retried submissions.

| Method and path | Who and input | Result |
| --- | --- | --- |
| `GET /lots` | Catalogue readers. Filters `cropId,gradeId,pickupFromUtc,pickupUntilUtc`, opaque `cursor`. | Public summaries with crop, grade, stock, pickup window, price, term and a continuation cursor. Keep precise collection directions and private request links out of the public projection. Sort by pickup start, then lot ID. Return at most 50. |
| `POST /lots` | Farmer supplies crop, grade, available grams, price/kg, payment term and optional advance %, collection point/window and optional packing details. | 201, owner view and ETag. |
| `GET /farmers/{farmerId}/lots` | Owning Farmer. | Include their published, sold-out and withdrawn listings with current ETags. |
| `GET /lots/{lotId}`, `PATCH /lots/{lotId}`, `POST /lots/{lotId}/withdraw` | Read published summary. Only the owning farmer may edit or withdraw the lot. | Edit returns updated owner view and ETag. Keep a sold-out or withdrawn lot accessible in its owner's history. References to these lots expose only the reader's permitted summary or committed snapshot. |
| `POST /requests` | Buyer supplies crop, grade, requested grams, destination, delivery window, optional date pair and optional distinct `lotIds`. | 201, Open request with revision 1 and ETag. |
| `GET /requests`, `GET /requests/{requestId}` | Buyer sees their requests. Coordinator sees unassigned work queue summaries with the item ETag for claiming, and assigned detail under Mahir's policy. | Request summary/detail, suggested listings and current revision. Only the owner buyer can amend or cancel. |
| `PATCH /requests/{requestId}`, `POST /requests/{requestId}/cancel` | Owner, Open request, matching ETag. | Updated request with new revision and ETag. A fulfilled request returns 409. Use the sales route for confirmed-plan cancellation. |

For a request with no preferred lot, accept an empty `lotIds` array. At quote time the coordinator can select a different matching source and the buyer sees the selected source before acceptance. Scope child lookups to the actual parent and apply the same policy to related-resource links. Anonymous protected calls return 401, forbidden calls return 403, missing permitted resources return 404. Wrong lifecycle state or insufficient inventory returns 409. Dates for requested storage cover the arrival day and exclude the departure day. Exchange pickup/delivery instants in UTC with a trailing Z. Preserve the calendar dates as submitted. A one-night stay spanning 30 November to 1 December consumes the 30 November Asia/Dhaka bay-day. At quotation, validate a feasible collection, requested stay and delivery against the actual trip.

## Calls across modules

The module implements the [Sales planning interface](../BusinessLogic/Services/Sales/Planning/PlanningPorts.cs) and [allocation interface](../BusinessLogic/Services/Sales/Contracts/ModuleOrderContracts.cs) as written. The [planning fixture](../tests/HarvestBridge.IntegrationTests/Sales/FixturePlanning.cs) and [allocation fixture](../tests/HarvestBridge.IntegrationTests/Sales/FixtureOrders.cs) show the facts and side effects that Sales expects. They provide synthetic records in tests.

| Consumer → Marketplace | Contract and obligation |
| --- | --- |
| Sales quotation | `RequestAsync` returns `RequestFacts` with ownership, assignment, status, revision, crop/grade, destination, dates and grams. `LotAsync` returns `LotFacts` with the supplier, commercial revision, current grams, terms and pickup details. Return null for a missing row. Sales copies accepted terms into immutable quote lines. |
| Sales request claim | `ClaimAsync` conditionally updates the open, unassigned request for the supplied cooperative and rowversion. Return the stored assignment, revision and new rowversion. Sales has already authorized the coordinator and checked the ETag. |
| Sales confirmation | `LockRequestsAndLotsAsync` locks requests and then lots in the supplied order until commit. Sales checks the current revisions, compatibility and aggregate capacity under those locks. `ReserveLotsAsync` decrements available grams and creates allocations using the new Sales order-line IDs. `FulfilRequestsAsync` marks the related requests Fulfilled. |
| Sales cancellation | `LockStockForReleaseAsync` locks the relevant lots in lot ID order before Logistics locks the trip and days. `ReleaseUnusedStockAsync` changes Reserved → Released once, restores the allocated grams and returns the actual grams restored. |
| Logistics custody | Agree the collection and return operations with Ahnaf. On verified pickup, change Reserved → Collected. A verified physical return to the farmer before dispatch changes Collected → Returned and restores grams once. Receiving consumes collected produce. |

Pass the caller's open unit of work to all mutation ports. Lock the plan first for collection, cancellation and physical returns. Apply the recorded `AllocatedG` on release or return and require an exact prior-state match in the same transaction as the balance change. This limits each line’s release to the grams it originally reserved. Use the shared lock order for all resources. A competing farmer edit uses a single conditional update on lot ID and rowversion. Whichever write commits second must reread the lot or fail its capacity/version check. Expose allocation mutations only through in-process ports.

## Implementation sequence and evidence

Use the [Sales workflow fixture](../tests/HarvestBridge.IntegrationTests/Sales/SalesWorkflowTests.cs) as a starting point for confirmation and cancellation coverage. Existing tests run against synthetic Marketplace data. Sales tests exercise the registered Marketplace services, with a fixture supplying Logistics facts.

```sh
dotnet test HarvestBridge.slnx --filter FullyQualifiedName~SalesWorkflowTests
```

Include these checks in the PR.

- **Publication and access.** Publish 400 kg and verify the API shows `"400000"`. Check payment percentages at 0, above 100, exactly 100 and null. Verify a different farmer cannot edit the lot, including by using the linked farmer route. Verify a stale edit returns 412.
- **Requests and quotes.** Submit a request and confirm the stock remains `"400000"`. Check invalid crop/grade pairs, duplicate references and inverted dates. A change to terms or a request revision invalidates its old quote. A stock-only sale can still permit confirmation if there are enough grams. A withdrawn lot cannot be confirmed.
- **Booking and return.** On a [disposable SQL Server database](postman/README.md#automated-evidence), race an edit with confirmation and test two orders drawing on the same lot. Check stock, allocation rows and request status after a rollback. Repeat release of a withdrawn lot and verify only its hidden balance changes once. Include permission and catalogue workload results when available. [Acceptance cases](acceptance.md)
