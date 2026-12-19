# Team workflow and integration order

Use `Mahir` as the integration branch. It contains the shared API, portal and the Identity, Sales, Settlement and Marketplace migrations. Start feature work there and open pull requests back into `Mahir`. Mahir reviews shared code and handles the final merge into `main`. [Merged Settlement PR](https://github.com/17324Mahir/FarmerFriendly/pull/1)

## Quick start

### Work in a branch

For a fresh clone, choose the branch name for your work from the table below. This example starts Rafayet’s Marketplace work.

```sh
git clone https://github.com/17324Mahir/FarmerFriendly.git
cd FarmerFriendly
git fetch origin
git switch -c feature/rafayet-marketplace --no-track origin/Mahir
```

| Owner | Feature branch | Open first |
| --- | --- | --- |
| Rafayet | `feature/rafayet-marketplace` | [Marketplace guide](marketplace.md) |
| Ahnaf | `feature/ahnaf-logistics` | [Logistics and Tracking guide](logistics.md) |
| Chinmay | `feature/chinmay-settlement-followup` | [Settlement follow-up](settlement.md#start-here) |

If you already have a feature branch, switch to it and commit or stash your local edits before bringing in the new layout.

```sh
git fetch origin
git merge origin/Mahir
```

If Git reports a conflict on a moved file, carry your feature changes into the file’s new location and resolve the conflict there. Move any new files left in the old directories into the corresponding tier. Put controllers in `Presentation/Api/`, portal screens in `Presentation/Portal/`, services and DTOs in `BusinessLogic/`, and EF models and repositories in `DataAccess/`. Run the solution tests before opening your pull request. [Repository layout](architecture.md#repository-layout)

If you have a standalone prototype, start a feature branch from `origin/Mahir` and bring the relevant module files into the shared solution. [Settlement PR example](https://github.com/17324Mahir/FarmerFriendly/pull/1)

### Run the tests and the app

Install the [.NET SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) pinned in [`global.json`](../global.json), then run the following from the repo root. The default tests use isolated fixtures and can run while the shared VM is offline.

```sh
dotnet tool restore
dotnet restore HarvestBridge.slnx
dotnet test HarvestBridge.slnx
```

To use the live development database, send Mahir your name, current public IPv4 address and SSH public key from the `.pub` file. He will set up your tunnel access and individual SQL login. Follow [connect from your computer](windows-sql-server.md#connect-from-each-teammates-computer) to verify the server fingerprint and set `ConnectionStrings:HarvestBridge` in your local .NET User Secrets. The team VM normally runs **8:00 pm–6:00 am Dhaka time** through the night starting December 31.

```sh
dotnet dev-certs https --trust
dotnet run --project Presentation/Api/HarvestBridge.csproj --launch-profile https
```

Open [API readiness](https://localhost:7062/api/v1/health/ready). HTTP 200 confirms the connection and required migrations. If it returns 503, check that the VM and SSH tunnel are running and that your API checkout matches the shared schema. If readiness works and a particular route returns `module_unavailable`, check which adapter that workflow needs. The [local OpenAPI document](https://localhost:7062/openapi/v1.json) lists the routes currently registered in the development host.

The existing portal runs at [localhost:3000](http://localhost:3000). Use the [portal setup and role previews](../README.md#run-the-portal-locally) to see the screens and request fields for your module. The previews use sample data and work offline.

### Follow the tier conventions

| When you add… | Use this existing pattern |
| --- | --- |
| A route and role check | Add a controller under `Presentation/Api/Controllers/`. Use the existing role policies and check ownership or provider membership against the requested resource in the business tier. Start with [SettlementController](../Presentation/Api/Controllers/SettlementController.cs) and [ParticipantResource](../BusinessLogic/Services/Identity/ParticipantResource.cs). |
| A use case | Add the service and DTOs in `BusinessLogic/`. Use [SettlementService](../BusinessLogic/Services/Settlement/SettlementService.cs) to see how a service combines access checks, business rules, and the shared transaction. |
| A model | Add entities under `DataAccess/Model` and EF mappings under `DataAccess/EF`. The shared host uses [HarvestBridgeDbContext](../DataAccess/EF/HarvestBridgeDbContext.cs). [SettlementModel](../DataAccess/EF/SettlementModel.cs) shows schema, keys and constraints. Ask Mahir to review context, migration and cross-module foreign-key changes. |
| A write or an adapter | Use the shared [CommandRunner](../DataAccess/Repositories/CommandRunner.cs). An adapter uses the context and open transaction it receives in `SalesScope`. The caller owns commit and retries. [OrderHandoffs](../BusinessLogic/Services/Sales/Orders/OrderHandoffs.cs) shows how the modules work together. |
| An HTTP test | Use the host’s test accounts, session cookie and `X-CSRF-TOKEN`. Send a UUID in `Idempotency-Key` for commercial writes and pass `If-Match` when editing a versioned resource. Use the [wire types and error codes](contracts.md) and the [Postman setup](postman/README.md). |

Use the shared VM for team smoke tests with synthetic records. Run destructive setup, concurrency and rollback tests in an isolated test database. Mahir reviews and applies migrations to the shared database. [SQL Server test setup](postman/README.md#automated-evidence)

## Next work by owner

| Owner | First change to review | Follow-up |
| --- | --- | --- |
| Mahir | Review Logistics mappings and register its adapters in the shared API. | Generate or review the next migrations, wire cross-module foreign keys and run the full Appendix A workflow when the adapters are ready. |
| Rafayet | Publish a lot, submit a buyer request and claim it through the existing Sales route. | Verify returns with Ahnaf’s durable evidence adapter once available. |
| Ahnaf | Publish a trip and return its facts through `ISalesLogistics`. | Add fare approval, bay-day booking, custody and Settlement evidence. Build driver tracking after dispatch works. |
| Chinmay | Run the merged Settlement fixture and confirm the expected receipt figures. | Connect the real dispatch/Received handoff with Ahnaf and verify that resolving a dispute or recording a payment leaves earlier exports unchanged. |

## Table ownership and dependencies

Each module owner writes the entity and EF Core configurations for their schema. Mahir owns the shared DbContext, cross-module foreign keys, integrated migrations and transaction runner. Use the owning module’s contracts for cross-module reads and writes.

### Mahir — Platform, Identity and Sales

The shared host already provides account login and policies, coordinator assignment, plans, versioned quotations, buyer consent, confirmation, cancellation and integration tests.

- Owns `identity`: Cooperatives, Users, Roles, UserRoles, UserClaims, RoleClaims, UserLogins and UserTokens.
- Owns `sales`: Plans, PlanRequests, QuoteVersions, QuoteLines, QuoteStorageDays, QuoteAcceptances, Orders, OrderLines, CommandResults and PlanEvents.
- Uses Rafayet’s Requests and Lots for quote inputs and LotAllocations for stock changes. Needs Ahnaf’s Trips, FareOffers, Bays, BayDays, StorageProfiles and reservation contracts for quotation and confirmation, plus HandlingEvents for order milestones. The host already registers Settlement for order summaries and cancellation closeout.

The `CoordinatorSales` migration installs Mahir’s ten sales tables after `InitialIdentity`. It enforces the relationships within Sales and Identity. The subsequent `Marketplace` migration links Sales to Requests, Lots and Grades and links LotAllocations back to OrderLines. Add Logistics references when its parent tables exist.

| Feature owner | Adapters to register with the shared .NET host |
| --- | --- |
| Rafayet | `ISalesMarketplace` for requests, lots and claims. `IMarketplaceOrderAllocation` for locking, reservation, fulfilment and release. |
| Ahnaf | `ISalesLogistics` for trip, fare and bay-day facts. `ILogisticsOrderAllocation` for bookings, custody evidence and buyer-visible milestones. `IProviderStaffProvisioning` for verified operator or driver membership. |
| Chinmay | The shared host registers `ISettlementOrders` for settlement summaries and final cancellation records. Settlement reads frozen Sales terms inside the shared transaction. |

Register adapters as scoped services. Logistics also implements `ISettlementShipmentEvidence` for actual dispatch weights and Received milestones, and calls Settlement’s `IAdvanceGate` before collection. A mutation must use the supplied database context and open transaction. Sales commits after every participating module succeeds. Until a required adapter is registered, the affected command returns HTTP 503 with code `module_unavailable`. The real host never seeds demonstration inventory. [Planning ports](../BusinessLogic/Services/Sales/Planning/PlanningPorts.cs) · [Order ports](../BusinessLogic/Services/Sales/Contracts/ModuleOrderContracts.cs) · [Settlement ports](../BusinessLogic/Services/Settlement/SettlementContracts.cs) · [Postman and test setup](postman/README.md)

### Rafayet — Marketplace

The [Marketplace handoff](rafayet-marketplace-handoff.md) covers crop and grade references, farmer listings, the public catalogue, buyer requests and the inventory adapter.

- Owns `market`: Crops, Grades, Lots, Requests, RequestLotRefs and LotAllocations.
- Needs Mahir’s Users and Cooperatives for actor and ownership scope, OrderLines for the allocation foreign key, and the shared transaction for confirming stock and fulfilling a request. Ahnaf supplies verified collection or physical return through the custody operations.

### Ahnaf — Logistics and Tracking

Build provider operations, fleet and fares, trip and bay-day capacity, storage and transport reservations, physical custody and private driver tracking.

- Owns `logistics`: Providers, ProviderStaff, Vehicles, Trips, FareOffers, StorageProfiles, Bays, BayDays, TripReservations, StorageReservations and HandlingEvents.
- Owns `tracking`: Sessions and Samples. Mahir provisions provider staff membership and Ahnaf owns its EF mapping.
- Needs Mahir’s Users and Cooperatives for staff and driver scope, Plans and OrderLines for reservations and events, and the accepted QuoteLines and QuoteStorageDays data for load requirements. Calls Rafayet’s stock custody operations for Lots and LotAllocations. Uses Chinmay’s advance clearance before pickup.

### Chinmay — Settlement

Payments, advance clearance, receiving, refunds, disputes and receipt exports are merged. The shared database has the `Settlement` migration. The remaining work for live receiving is supplying dispatch and Received evidence from Logistics.

- Owns `settlement`: Payments, Receipts, ReceiptLines, Disputes and Cancellations.
- Needs Mahir’s Users, Plans, Orders and OrderLines for actor, assignment and ownership, and the frozen QuoteLines for price, terms and charges. Needs Ahnaf’s confirmed dispatched grams from HandlingEvents through the shipment milestone contract. Writes the receipt and asks Logistics to add Received in the same transaction.

The [in-process contracts](contracts.md#in-process-integration) specify the shared transaction and module handoffs. The [database design](database-and-confirmation.md) links all six schema references.

## Open your pull request

```sh
git push -u origin HEAD
```

On GitHub select `Mahir` as the base and request Mahir’s review. Keep the PR to one testable change. Include the following in its description.

- The role, user action and route or screen you worked on.
- Changed tables, interfaces and any data needed to run the example.
- The test command and actual results for a successful action and a rejected action. For writes, show what changed or stayed intact in the database.
- Dependencies that still use a fixture and the relevant [acceptance scenario](acceptance.md).

If another owner’s contract needs to change, show the change in the same PR and ask that owner to review it. Mahir coordinates shared startup and migration changes, then reruns the affected integration tests.

## Merge sequence and migration ownership

| Gate | What can proceed together | Mahir’s integration action |
| --- | --- | --- |
| 1 · Foundation in place | Identity, Sales and Settlement migrations are applied. Use the pinned tools, shared contracts and existing test fixtures. | Maintain the common host, shared database and test commands. |
| 2 · Add Marketplace and Logistics schemas | Each owner submits a focused mapping change and synthetic test data. Module-owned configurations keep work reviewable. | Add cross-module foreign keys, alternate keys and indexes once the target tables exist. Generate the shared migration from the current snapshot. |
| 3 · Connect live features | Rafayet verifies Marketplace against Ahnaf’s Logistics and Tracking implementation. Chinmay tests the merged Settlement workflow with the live Logistics adapter. | Review and register real adapters with their authorization, reservation and transaction tests. |
| 4 · Full shipment | Owners jointly exercise advance clearance, collection/storage, dispatch, receipt and refunds. Ahnaf and Chinmay can finish tracking and export views in parallel. | Merge confirmation/cancellation, run the real SQL Server races and all Appendix A operations through HTTP, then integrate the portal views. |

For gate 2, create parent tables and unique targets first, then add the cross-module FKs when all targets exist. This handles Sales plans → Logistics trips and Logistics fare approvals → Sales plans. Use `NO ACTION` on commercial links. Before merging a schema change, Mahir applies the migration to an empty database and a copy of the previous schema with representative seed data. Check alternate keys, filtered indexes, FKs and constraints in SQL Server. Each later model PR describes the required change and backfill. Mahir generates a migration from the latest integrated snapshot, verifies it, and commits it with the model before release.

## Definition of a merge-ready slice

* Relevant role and resource policies are enforced through the real API. Module tests cover the allowed action, an unauthorized actor, invalid input and stale or duplicate submissions where applicable.
* Changed wire fields and public ports have a concrete request/result example and a consumer test. DbContext and transaction ownership agree with the contracts guide.
* Capacity, concurrency, unique-key and financial changes run against SQL Server. Bring a short reproducible before/after example to review. Use fake adapters for isolated domain tests.
* Deployment secrets, real coordinates, payment evidence and real user records stay outside fixtures and PRs. Verify the portal path and API response using synthetic accounts.
* Mahir checks compatibility with already merged branches, reviews generated SQL and reruns the end-to-end tests for affected handoffs. The performance and recovery workloads are pilot acceptance gates. Record their measured results on the integrated deployment.

[Folder ownership and access](architecture.md) · [Integration contracts](contracts.md) · [Demonstration and quality targets](acceptance.md)
