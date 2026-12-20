# Ahnaf: Logistics and Tracking implementation handoff

This implementation connects Ahnaf's Logistics and Tracking responsibilities to the existing Identity, Marketplace, Sales and Settlement modules. It targets the integrated `Mahir` baseline at commit `07e502f5a0a152e87dff93f161588a0244e0ede5`, with the repository's .NET SDK `10.0.405` and EF Core `10.0.16` versions.

The requirement references are [Logistics](logistics.md), [database and confirmation](database-and-confirmation.md), and the [shared HTTP contracts](contracts.md). The executable HTTP demonstration and its setup are documented in the [Ahnaf Postman README](postman/Ahnaf-README.md).

## Implemented HTTP surface

All paths below are relative to `/api/v1`. Authentication, the current participant role, cooperative, provider membership and resource assignment are checked on the server.

| Area | Routes | Access and behavior |
| --- | --- | --- |
| Reference providers and vehicles | `GET /providers`; `GET /vehicles`; `POST /vehicles` | Coordinators read cooperative reference data. Operators see their own provider resources. Transport operators publish vehicles with rated gross grams and crate positions. |
| Approved handling profiles | `GET /storage-profiles`; `POST /storage-profiles` | Coordinators and storage operators read profiles. Storage operators publish immutable crop-bound revisions for their own provider. |
| Trips and availability | `GET /trips`; `GET /trips/{id}`; `POST /trips`; `PATCH /trips/{id}` | Transport operators publish and edit their provider's trips. Coordinators see their assigned trips. Search supports destination, delivery windows and both capacity dimensions. |
| Fare approval and transport work | `GET /trips/{id}/fare-requests`; `POST /trips/{id}/fare-offers`; `GET /trips/{id}/manifest` | The trip's transport operator reviews plan demand, route/windows, current fare revisions and confirmed handling lines. Each approved fare is an immutable plan/trip revision. |
| Bays and service days | `GET /storage-bays`; `POST /storage-bays`; `PATCH /storage-bays/{id}`; `PUT /storage-bays/{id}/days/{date}`; `GET /storage-bays/{id}/arrivals` | Storage operators manage their own bays and daily capacity. Coordinators search active bays. A stay search requires suitable capacity on every requested night. |
| Physical handoffs | `POST /order-lines/{id}/collection`; `/storage-intake`; `/storage-release`; `/physical-return` | The trip's transport operator records collection and physical return. The booked bay's storage operator records intake and release. Actors and event times come from the server. |
| Trip lifecycle | `POST /trips/{id}/dispatch`; `/complete`; `/cancel` | The transport operator dispatches and completes. Only the assigned coordinator cancels the trip; closure after dispatch requires a disposition for each affected plan. |
| Driver consent and samples | `GET /driver/trips`; `POST /trips/{id}/tracking-sessions`; `POST /tracking-sessions/{id}/end`; `POST /tracking-sessions/{id}/fixes` | The assigned driver explicitly starts sharing during dispatch, uploads samples and can stop sharing. Provider membership and the current assignment revision are enforced. |
| Live position | `GET /trips/{id}/latest-position` | Only the trip's assigned coordinator can read its eligible current position. Unavailable responses omit coordinates and responses use `Cache-Control: private, no-store`. |

Unsafe requests require the current CSRF token. Commercial and consent POSTs require a nonempty UUID `Idempotency-Key`; PATCH and PUT accept an optional key. Authorized creation replay returns 200 with the original resource result. Reusing a key for a different command body returns 409. GPS fixes use `(SessionId, SampleId)` as their replay key and recheck active consent before accepting a duplicate.

Trip/bay edits and trip lifecycle transitions require the current `If-Match` ETag. A new bay-day requires `If-None-Match: *`; an existing day requires `If-Match`. Missing required preconditions return 428, stale preconditions 412, and capacity or lifecycle conflicts 409. Paged resource lists use an opaque ID cursor and at most 50 items.

Bigint IDs and gram quantities are JSON digit strings; BDT amounts are strings with two decimal places. Identity user IDs and crate counts are numbers. Tracking coordinates and accuracy are JSON numbers. Instants have explicit timezones and are normalized to UTC milliseconds. Storage dates use `YYYY-MM-DD` in `Asia/Dhaka`, with arrival inclusive and checkout exclusive.

## Cross-module ports

The implementations are registered in [BusinessLogic/DependencyInjection.cs](../BusinessLogic/DependencyInjection.cs); [DataAccess/DependencyInjection.cs](../DataAccess/DependencyInjection.cs) registers the Logistics repository.

| Port | Implementation and responsibility |
| --- | --- |
| `ISalesLogistics` | `SalesLogisticsAdapter`: supplies trip availability, the latest approved fare, and bay-day/profile eligibility during quotation. |
| `ILogisticsOrderAllocation` | `LogisticsOrderAllocation`: revalidates persisted accepted quotations, locks resources, reserves aggregate transport/storage capacity, releases unused allocations, and returns shipment progress inside Sales' transaction. |
| `IProviderStaffProvisioning` | `ProviderStaffProvisioning`: validates active provider kind, cooperative and the participant's current role, then adds membership inside Identity's account-creation transaction. |
| `IMarketplaceCustodyEvidence` | `LogisticsMarketplaceEvidence`: exposes persisted collection, return and dispatch facts for the exact order/lot quantities. |
| `ISettlementShipmentEvidence` | `LogisticsShipmentEvidence`: supplies saved dispatched grams and appends Received milestones inside Settlement's receipt transaction. The actor is verified from the saved receipt's `IssuedBy` and the order's buyer. |
| `ILogisticsCapacityService`, `ITrackingService` | `LogisticsCapacityService`, `TrackingService`: serve capacity/reference endpoints and consent-based tracking. |

Collection calls Settlement's `IAdvanceGate` before taking custody. Handling calls Marketplace's `IMarketplaceCustody` for collection/physical return and Sales' `OrderLifecycle.UpdateFromEvidenceAsync` when new evidence can finalize an order or plan. These calls share the caller's context and transaction; the adapters never commit independently.

## Reference data and participant setup

The Logistics migration seeds these synthetic pilot organizations in cooperative `1`:

| Provider ID | Kind | Name |
| --- | --- | --- |
| `1` | Transport | Pilot Transport A |
| `2` | Transport | Pilot Transport B |
| `3` | Storage | Pilot Storage A |
| `4` | Storage | Pilot Storage B |

It does not seed participant accounts, passwords, memberships, vehicles, trips or storage bookings. The existing Marketplace seed is **crop `1` (Tomatoes), grade `2` (A)**. Use that pair in the supplied scenarios; do not substitute grade `1`.

Farmers and buyers use public registration. The deployment operator provisions Coordinators, TransportOperators, StorageOperators and Drivers with the existing `provision-participant` command. The connecting SQL principal must have the documented `db_owner` or `HarvestBridgeProvisioner` provisioning permission. For example:

```sh
dotnet run --project Presentation/Api/HarvestBridge.csproj --launch-profile https -- \
  provision-participant --role TransportOperator \
  --email 'transport@example.test' --display-name 'Test transport operator' --provider-id 1
```

Replace the example identity with the intended participant. The command prompts for the initial password. Transport operators and drivers need an active Transport provider; storage operators need an active Storage provider. Coordinators omit `--provider-id`. A wrong provider kind, cooperative, inactive provider or incompatible participant role is rejected, and failed provisioning rolls back account creation with membership creation.

### Trusted trip coordinator assignment

The server configuration key is `Logistics:CoordinatorByProvider:<providerId>`, with the active coordinator's integer Identity user ID as its value. For provider `1`, set the actual deployment-supplied ID in local User Secrets:

```sh
dotnet user-secrets set 'Logistics:CoordinatorByProvider:1' '<coordinator-user-id>' \
  --project Presentation/Api/HarvestBridge.csproj
```

Replace the placeholder first. The configured user must be an active Coordinator in the provider's cooperative. If the mapping is absent, the server can select the cooperative's sole active coordinator. Zero or multiple candidates return `409 coordinator_assignment`. Trip request bodies do not accept `coordinatorId`, so the publishing operator cannot nominate a different trusted coordinator.

## Handling profiles and packing declarations

`StorageHandlingFactory.For(profile)` creates paired eligibility and checklist products for the same saved profile ID. Each profile binds a provider, approved `CropId`, profile code, revision and factory kind. Its crop must match the lot's crop.

| Factory kind | Required words in the lot's packing declaration | Example |
| --- | --- | --- |
| `VentilatedCrates` | `crates` | `Clean ventilated crates` |
| `CoveredDry` | Both `covered` and `dry` | `Covered dry packing` |

Matching is case-insensitive by complete alphabetic word. These are explicit pilot packing rules combined with operator crop approval; they do not infer storage suitability for other crops. Intake must answer every question returned for the exact booked profile once, with no unknown or duplicate question, and every answer must pass. The saved event retains the profile ID and checklist evidence.

Profile publication creates a new row using the expected previous revision. It never edits an old version. A line's complete stay uses one bay and compatible profile version. Once a bay-day has any booking history, its profile remains frozen even if all reservations are later released.

## Transaction and lifecycle invariants

- Confirmation rechecks the persisted accepted quote, its current round, request/lot facts, latest fare revision, route/windows, profile and complete stay. Demand is aggregated before checking trip grams, trip crates, fare budget and every storage day's two limits. Any failed resource aborts the whole confirmation.
- Unique constraints prevent duplicate trip reservations per line, duplicate storage reservations per line/day, duplicate handling milestones, duplicate fare/profile revisions, and multiple open tracking sessions per trip. Foreign keys use `NO ACTION`; released rows remain history.
- Published trip limits cannot fall below used grams/crates or committed fare. A booked trip retains its accepted vehicle, destination and windows. After dispatch, capacity editing permits only driver reassignment.
- Collection requires a Confirmed plan, Held line and recorded advance clearance. Storage intake requires collection, the booked profile/checklist and the current Dhaka service day. Intake also counts actual occupied custody, including overdue stays, against both physical limits.
- Storage release ends storage custody and decrements its active day balances once. Cancellation releases unused reservations; collected produce keeps its transport allocation until verified physical return. Return restores Marketplace inventory and releases the transport portion exactly once.
- Dispatch requires every active line to be collected, every participating plan to remain Confirmed, and booked storage to have recorded intake and exit. It records actual saved dispatch grams. Completing or exceptionally closing a trip preserves those facts for later buyer receipts and settlement.
- Reassignment increments `DriverAssignmentRevision` and closes the old tracking session in the same transaction. Driver stop and trip closure also end sharing. The newest eligible capture wins; an equal capture time uses the earliest inserted sample. Delayed uploads cannot move the displayed position backward. A saved eligible fix becomes stale from 60 seconds.

The resource order is **plan IDs ascending → Marketplace request/stock locks → trip → bay IDs ascending → bay-day IDs ascending → tracking session**. Trip-wide lifecycle operations discover all participating plans, lock them in order and recheck membership under the trip lock; growth requires rollback and retry. Bay locks serialize physical occupancy checks with intake and day publication. Catalog creation uses its provider lock; day publication uses bay then day. Tracking-only writes use trip then session.

SQL Server resource locks use `UPDLOCK, HOLDLOCK` within the shared serializable command transaction. Mutable SQL entities use rowversion; portable SQLite tests use generated concurrency bytes. Fresh authorization runs before saved command replay. SQLite execution does not establish SQL Server's contention behavior.

## Migration and shared SQL Server handoff

The new migration is [`20261219135205_LogisticsTracking.cs`](../DataAccess/Migrations/20261219135205_LogisticsTracking.cs), together with its generated designer and updated `HarvestBridgeDbContextModelSnapshot.cs`. It follows `20261219130342_Marketplace`. Existing applied migrations remain unchanged.

It adds 11 tables in `logistics` and 2 in `tracking`, with explicit references to `identity`, `market` and `sales`. Money uses `decimal(19,2)`, UTC instants `datetime2(3)`, service dates `date`, coordinates `decimal(9,6)`, and accuracy `decimal(10,2)`. Provider-kind checks and composite foreign keys prevent assigning transport resources to storage providers or the reverse.

Give the database owner the migration, generated SQL and current application revision for review. The owner should verify the existing migration history, test the migration on a disposable SQL Server database, apply it through the established deployment process, and confirm the application principal has the needed access to the new schemas. Applying migrations to the shared Azure database is a separate deployment action; this implementation handoff has not performed it.

The existing bootstrap grants `HarvestBridgeProvisioner` access to Identity only. After the new migration, the database owner must also grant the provider lookup and membership permissions before using that restricted role to provision operators or drivers:

```sql
GRANT SELECT ON OBJECT::[logistics].[Providers] TO [HarvestBridgeProvisioner];
GRANT SELECT, INSERT ON OBJECT::[logistics].[ProviderStaff] TO [HarvestBridgeProvisioner];
```

Run those grants in the intended application database through the deployment process. A `db_owner` provisioning login already has access. The generated migration SQL does not change database role grants; they remain the database owner's deployment configuration.

Use the existing certificate and SSH tunnel workflow in [Windows SQL Server setup](windows-sql-server.md), with `ConnectionStrings:HarvestBridge` in local .NET User Secrets. Readiness must return 200 against the intended database. It checks mapped Logistics/Tracking tables and columns; SQL Server readiness also rejects pending migrations or model changes.

## Validation evidence and remaining limits

**Final local verification on 19 December 2026:** the complete solution test run, with `HARVESTBRIDGE_RUN_AHNAF_POSTMAN=1`, reported **250 total, 242 passed, 0 failed and 8 skipped**. This includes the exported 88-request Logistics collection executing successfully through Newman against the real API and module services. The portal production build also succeeded. EF reported no model changes since the generated LogisticsTracking migration, and its idempotent upgrade SQL was generated for review. See the final delivery guide for the exact commands and environment; ordinary `dotnet test` does not enable the Newman run automatically.

The included tests cover model constraints, provisioning, factory/checklist behavior, authenticated capacity APIs, real pooled booking and handoffs, advances, cancellation/return, dispatch/receipt integration, tracking privacy and reassignment, and missing-schema readiness. The [Postman README](postman/Ahnaf-README.md) describes the isolated real-API Newman fixture and the manual collection setup.

SQL Server execution was **not performed** in this environment. The opt-in concurrency tests require `HARVESTBRIDGE_TEST_SQLSERVER` pointing to a disposable test database. SQLite tests, EF model checks and generated migration SQL do not prove SQL Server lock scheduling, contention recovery, migration execution or query-plan performance. No live Azure VM connection, shared database mutation, remote Git push or PR was performed by this handoff. Real-device geolocation, foreground/background browser behavior, production load targets and live map freshness still require deployment/device acceptance checks.
