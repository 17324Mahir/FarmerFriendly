# Marketplace allocation and custody integration

Rafayet owns the `market.LotAllocations` records and available lot balances. Sales owns accepted quotes and orders. Logistics owns verified physical movements. These modules must share the command's `HarvestBridgeDbContext` and open transaction.

## Registration

Register `LotAllocationRepository` as scoped in DataAccess. Register `IMarketplaceOrderAllocation` with `MarketplaceOrderAllocation`, and `IMarketplaceCustody` with `MarketplaceCustody`, as scoped in BusinessLogic. Both services must receive the same scoped repository and context.

Do not register a permissive production implementation of `IMarketplaceCustodyEvidence`. Ahnaf supplies the real evidence adapter. Until it is registered, collection and physical-return mutations return `503 module_unavailable`.

The shared database needs a migration containing the new `market.LotAllocations` table. Coordinate this migration with Mahir. The allocation adapter does not create, migrate, or connect to the shared database independently.

## Confirmation

Existing Sales confirmation already takes the plan lock, then calls `LockRequestsAndLotsAsync`. Requests lock in ascending ID order, followed by lots in ascending ID order. Transport resources follow those locks.

Sales persists orders and source lines before passing their IDs to `ReserveLotsAsync`. Marketplace reads the real orders, accepted quotes, and source lines; a caller cannot substitute another lot, quantity, buyer, request, or order-line ID. Every accepted source must appear exactly once in its order's booking.

Marketplace checks the combined grams of every new allocation against the locked lot's available balance. It deducts that combined amount and inserts one allocation per order line. `FulfilRequestsAsync` then marks each complete source request Fulfilled. Each flush remains inside the caller's transaction, including Logistics reservations. Any later failure must escape the command callback so that the shared transaction rolls back.

An identical complete Reserved allocation replay changes no stock. Partial or already closed allocation batches are conflicts. Allocation changes use the lot's rowversion without changing its commercial `OfferRevision`; a simultaneous owner edit must still match its original rowversion.

## Cancellation

The existing Sales aftercare flow locks the plan and all relevant lots before asking Logistics to release unused transport. Marketplace restores only allocations that are still Reserved. It uses their recorded `AllocatedG`, changes their state to Released once, and returns the actual grams restored.

Already Released or Returned allocations restore zero grams. Collected allocations reject this unused-stock path until the physical return is verified. Dispatch or receipt evidence blocks restoration. A withdrawn lot remains withdrawn when its hidden balance is restored. Fulfilled buyer requests remain fulfilled after their orders are cancelled.

## Logistics custody call sequence

The physical command must authorize its actor and then perform this sequence in one shared transaction:

1. Call `IMarketplaceCustody.LockSourcesAsync(scope, planId, selectedLineIds, ct)`. This acquires the plan lock and every source lot on that plan in ascending lot-ID order. It validates the selected lines without requiring physical evidence yet.
2. Acquire Logistics trip, day, and physical-resource locks in the shared order. Record the verified pickup or full physical return and flush those records through `scope.Db.SaveChangesAsync(ct)`.
3. Call `MarkCollectedAsync` for pickup or `ReturnToFarmerAsync` for return, using the same scope, plan, and selected lines. These calls reuse the plan and lot locks. The evidence adapter reads the newly persisted physical facts through `scope.Db` in this transaction.
4. Call `OrderLifecycle.UpdateFromEvidenceAsync(scope, planId, actor, ct)` with the authorized actor so Sales can finish a pending cancellation or completion from the persisted evidence. Let the shared command runner commit after all steps succeed.

Do not take Logistics locks or write physical movements before step 1. Do not catch a failed stock transition and commit the physical movement anyway. Locking all plan lots up front lets a subset return safely trigger full-plan cancellation checks in step 4.

The `IMarketplaceCustodyEvidence` implementation must derive these facts from durable, verified Logistics records:

| Field | Required meaning |
| --- | --- |
| `PlanId`, `OrderId`, `OrderLineId`, `LotId` | The exact accepted source whose physical movements were verified. |
| `CollectedG` | Verified whole net grams collected for that source. |
| `ReturnedG` | Verified whole net grams physically returned to the originating farmer for that source. |
| `HasDispatched` | True once any dispatch or receipt has occurred; later events must not erase this history. |

Return null when there is no verified movement evidence. If the Logistics module or evidence source cannot be consulted, fail with `503 module_unavailable`; do not return a synthetic all-clear record.

Pickup requires the full recorded allocation quantity and changes Reserved to Collected without subtracting stock a second time. A return requires matching full collection and return quantities, no dispatch history, and changes Collected to Returned while restoring grams once. Partial physical returns need a separately agreed quantity protocol; this whole-line state machine deliberately rejects them. Receiving does not restore available stock.

These custody methods are in-process module ports, not public HTTP endpoints. The interface is ready for Ahnaf's integration; this change does not implement Logistics verification or claim that the physical hook is connected.

## Validation

The focused SQLite suite covers combined demand, duplicate reservation replay, rollback of orders and stock together, accepted-source mismatch, allocation foreign keys, withdrawn-stock release, request history, missing custody integration, collection, partial/after-dispatch return rejection, once-only return, and a higher-lot subset return followed by full-plan release.

```sh
dotnet test HarvestBridge.slnx --filter FullyQualifiedName~MarketplaceAllocationTests
```

The SQL Server concurrency test is opt-in. Supply `HARVESTBRIDGE_TEST_SQLSERVER` only for a disposable SQL Server user database. The existing `IsolatedSqlServer` harness creates a fresh generated schema, remaps all entities, rejects application-schema SQL, and removes only its owned test schema. The test races two plans for one lot and checks that an old farmer rowversion cannot overwrite the winning allocation.

```sh
dotnet test HarvestBridge.slnx --filter FullyQualifiedName~MarketplaceAllocationSqlServerTests
```

Without that environment variable, the SQL Server test is skipped. SQLite coverage does not prove SQL Server locking behavior. Run the full solution suite after registration and the shared migration review. These test sources were prepared without a .NET SDK in the assistant workspace; no passing build or test result is claimed here.