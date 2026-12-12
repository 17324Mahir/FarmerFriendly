# Team workflow and integration order

Mahir is the final reviewer and the only team member who merges into `main`. The three feature owners push branches to this repository and open pull requests. Send teammates the repository README so each person can find their own instructions, table definitions and acceptance cases.

## First assignments

| Owner | First PR | Next working slice | Evidence for Mahir |
| --- | --- | --- | --- |
| Mahir | Foundation with .NET 10 host, shared actor/policies, Identity, one DB context, transaction runner, HTTP conventions, portal shell and role fixtures | Request assignment, plan and versioned quotes, buyer consent, atomic confirmation/cancel, dashboard and final integration | Real SQL Server migrations, 36 authorization denials, retries, capacity race and Appendix A end to end |
| Rafayet | Marketplace mappings, Builder, lot search and buyer request contract fixtures | Farmer and buyer screens, request revisions and the stock adapter Mahir calls during confirmation/cancellation | Stock edits versus sales, no reservation on request, sold-out display, catalogue timing |
| Ahnaf | Logistics/tracking mappings, trip, fare, bay availability and reservation contract fixtures | Storage profiles and operator handoffs, driver session and coordinator-only map | Last-day rollback, multi-buyer capacity, custody race, stale fix and recovery probe |
| Chinmay | Settlement mappings, settlement calculator and advance-gate/dispatch fixtures | Payment evidence, buyer receiving, credits/refunds, disputes and immutable HTML/CSV exports | Collection gating, duplicate evidence, partial receipt, refund race and export figures/load |

## Table ownership and dependencies

Each module owner writes the entity and EF Core configurations for their schema. Mahir owns the shared DbContext, cross-module foreign keys, integrated migrations and transaction runner. Use the owning module’s contracts for cross-module reads and writes.

### Mahir — Platform, Identity and Sales

Build account login and policies, coordinator assignment, plans, versioned quotations, buyer consent, confirmation, cancellation and integration tests.

- Owns `identity`: Cooperatives, Users, Roles, UserRoles, UserClaims, RoleClaims, UserLogins and UserTokens.
- Owns `sales`: Plans, PlanRequests, QuoteVersions, QuoteLines, QuoteStorageDays, QuoteAcceptances, Orders, OrderLines, CommandResults and PlanEvents.
- Needs Rafayet’s Requests and Lots for quote inputs and LotAllocations for stock changes. Needs Ahnaf’s Trips, FareOffers, Bays, BayDays, StorageProfiles and reservation contracts for quotation and confirmation, plus HandlingEvents for order milestones. Needs Chinmay’s authorized settlement summary and cancellation closeout.

The `CoordinatorSales` migration installs Mahir’s ten sales tables after `InitialIdentity`. It enforces the relationships within Sales and Identity. At the shared database gate, add the external foreign keys once the referenced marketplace and logistics tables exist. Build that migration from the current Sales snapshot.

| Feature owner | Adapters to register with the shared .NET host |
| --- | --- |
| Rafayet | `ISalesMarketplace` for requests, lots and claims. `IMarketplaceOrderAllocation` for locking, reservation, fulfilment and release. |
| Ahnaf | `ISalesLogistics` for trip, fare and bay-day facts. `ILogisticsOrderAllocation` for bookings, custody evidence and buyer-visible milestones. `IProviderStaffProvisioning` for verified operator or driver membership. |
| Chinmay | The shared host registers `ISettlementOrders` for settlement summaries and final cancellation records. Settlement reads frozen Sales terms inside the shared transaction. |

Register adapters as scoped services. Logistics also implements `ISettlementShipmentEvidence` for actual dispatch weights and Received milestones, and calls Settlement’s `IAdvanceGate` before collection. A mutation must use the supplied database context and open transaction. Sales commits after every participating module succeeds. Until a required adapter is registered, the affected command returns HTTP 503 with code `module_unavailable`. The real host never seeds demonstration inventory. [Planning ports](../backend/Modules/Sales/Planning/PlanningPorts.cs) · [Order ports](../backend/Modules/Sales/Orders/ModuleOrderContracts.cs) · [Settlement ports](../backend/Modules/Settlement/SettlementContracts.cs) · [Postman and test setup](postman/README.md)

### Rafayet — Marketplace

Build crop and grade references, farmer listings, the public catalogue, buyer requests and the inventory adapter.

- Owns `market`: Crops, Grades, Lots, Requests, RequestLotRefs and LotAllocations.
- Needs Mahir’s Users and Cooperatives for actor and ownership scope, OrderLines for the allocation foreign key, and the shared transaction for confirming stock and fulfilling a request. Ahnaf supplies verified collection or physical return through the custody operations.

### Ahnaf — Logistics and Tracking

Build provider operations, fleet and fares, trip and bay-day capacity, storage and transport reservations, physical custody and private driver tracking.

- Owns `logistics`: Providers, ProviderStaff, Vehicles, Trips, FareOffers, StorageProfiles, Bays, BayDays, TripReservations, StorageReservations and HandlingEvents.
- Owns `tracking`: Sessions and Samples. Mahir provisions provider staff membership and Ahnaf owns its EF mapping.
- Needs Mahir’s Users and Cooperatives for staff and driver scope, Plans and OrderLines for reservations and events, and the accepted QuoteLines and QuoteStorageDays data for load requirements. Calls Rafayet’s stock custody operations for Lots and LotAllocations. Uses Chinmay’s advance clearance before pickup.

### Chinmay — Settlement

Build payment evidence, advance clearance, buyer receiving, credit and refunds, disputes and HTML/CSV receipt exports.

- Owns `settlement`: Payments, Receipts, ReceiptLines, Disputes and Cancellations.
- Needs Mahir’s Users, Plans, Orders and OrderLines for actor, assignment and ownership, and the frozen QuoteLines for price, terms and charges. Needs Ahnaf’s confirmed dispatched grams from HandlingEvents through the shipment milestone contract. Writes the receipt and asks Logistics to add Received in the same transaction.

The [in-process contracts](contracts.md#in-process-integration) specify the shared transaction and module handoffs. The [database design](database-and-confirmation.md) links all six schema references.

## Work in a branch

1. Clone FarmerFriendly, fetch `origin`, and branch from the agreed integration point. For normal work this is current `main`. Suggested short-lived names include `feature/rafayet-marketplace`, `feature/ahnaf-logistics`, `feature/chinmay-settlement` and `feature/mahir-sales`. Use another named branch for each independently reviewable follow-up.
2. Own the folders in the architecture guide plus your corresponding tests. If a feature requires another owner’s table or method, agree the input, result, invariants and fixture with them. Put contract changes in the same reviewed change set or in a small prerequisite PR. Mahir owns common authentication, startup, shared context and migration files.
3. Push your branch and open a PR against `main` or Mahir’s announced schema integration branch during the first model assembly. Include the user story and role, routes and screens, tables/constraints touched, dependencies, test commands and actual results. For a state-changing operation include one rejection case and the database state afterward. Link the acceptance scenario you exercised.
4. Update your branch from the current base before review. Resolve conflicts in your module and ask the other owner to review changed contracts. Mahir resolves shared startup/contract/migration conflicts and reviews the final diff. Use ordinary pushes and publish corrections to a shared branch as additional commits.
5. Mahir merges approved PRs, runs the integrated smoke scenario and tells the remaining owners which commit contains the shared contract. Team members start the next slice from that revision. GitHub usernames for the three teammates can be added to reviewer rules when supplied.

Example for Rafayet after the foundation is available, from a local clone.

```sh
git fetch origin
git switch -c feature/rafayet-marketplace origin/main
# Implement the marketplace slice, run its tests and commit the intended changes.
git push -u origin feature/rafayet-marketplace
```

Open the PR on GitHub, select the agreed base, and request Mahir’s review. Ahnaf and Chinmay use the same sequence with their branch names.

## Merge sequence and migration ownership

| Gate | What can proceed together | Mahir’s integration action |
| --- | --- | --- |
| 1 · Foundation | Agree wire types, public ports, role names, policy fixture, SQL types and Acceptance Appendix A. Feature owners can write unit tests and module mappings against these contracts. | Merge host, authenticated actor, API conventions and an initial Identity migration. Pin the .NET 10 toolchain and matching EF Core SQL Server/design/CLI versions. Publish local setup and working test entry points with the scaffold. |
| 2 · Shared database | Each owner submits a small mapping PR for their tables and supplies test data. Mahir contributes Sales mappings. Scalar foreign keys and module-owned configurations keep feature branches independent. | Assemble the reviewed model PRs on `integration/initial-schema`. Wire cross-module FKs, alternate keys and indexes with all entity types present. Generate **one** integrated domain migration and snapshot, and review it with the owners before merging. |
| 3 · Independent features | Rafayet implements marketplace, Ahnaf implements logistics, Chinmay implements settlement. Use the merged physical model and contract fixtures. Sales quotation and acceptance can proceed against the fixtures. | Merge each module with its real adapter and policy tests. Bind the transaction runner to the real adapters only once their implementations are ready. |
| 4 · Full shipment | Owners jointly exercise advance clearance, collection/storage, dispatch, receipt and refunds. Ahnaf and Chinmay can finish tracking and export views in parallel. | Merge confirmation/cancellation, run the real SQL Server races and all Appendix A operations through HTTP, then integrate the portal views. |

For gate 2, create parent tables and unique targets first, then add the cross-module FKs when all targets exist. This handles Sales plans → Logistics trips and Logistics fare approvals → Sales plans. Use `NO ACTION` on commercial links. Before merging a schema change, Mahir applies the migration to an empty database and a copy of the previous schema with representative seed data. Check alternate keys, filtered indexes, FKs and constraints in SQL Server. Each later model PR describes the required change and backfill. Mahir generates a migration from the latest integrated snapshot, verifies it, and commits it with the model before release.

## Definition of a merge-ready slice

* Relevant role and resource policies are enforced through the real API. Module tests cover the allowed action, an unauthorized actor, invalid input and stale or duplicate submissions where applicable.
* Changed wire fields and public ports have a concrete request/result example and a consumer test. DbContext and transaction ownership agree with the contracts guide.
* Capacity, concurrency, unique-key and financial changes run against SQL Server. Bring a short reproducible before/after example to review. Use fake adapters for isolated domain tests.
* Deployment secrets, real coordinates, payment evidence and real user records stay outside fixtures and PRs. Verify the portal path and API response using synthetic accounts.
* Mahir checks compatibility with already merged branches, reviews generated SQL and reruns the end-to-end tests for affected handoffs. The performance and recovery workloads are pilot acceptance gates. Record their measured results on the integrated deployment.

The foundation PR should make these verification commands usable from the repository root. Supply the local SQL Server connection using development secrets and provision a disposable test database before running integration tests.

```sh
dotnet restore HarvestBridge.slnx
dotnet build HarvestBridge.slnx --no-restore
dotnet test HarvestBridge.slnx --no-build
```

[Folder ownership and access](architecture.md) · [Integration contracts](contracts.md) · [Demonstration and quality targets](acceptance.md)
