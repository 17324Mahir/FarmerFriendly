# FarmerFriendly assignment requirements

FarmerFriendly is a Web API design for a cooperative that pools produce orders, transport and optional storage. The submission requires a running API, a migrated SQL Server database and an importable Postman collection with test evidence.

## Required architecture and deliverables

| Requirement | Planned design | Evidence for submission |
| --- | --- | --- |
| Web API application | ASP.NET Core 10 with versioned `/api/v1` routes, EF Core 10 and SQL Server. | Commit the API project, migrations and startup steps. Run the API with the acceptance fixture. |
| Authentication and authorization | ASP.NET Core Identity cookie sessions, antiforgery checks for mutations, six participant roles and resource policies. | Demonstrate login and logout, anonymous 401, authenticated 403 and permitted owner actions. |
| DTOs and mapper | Validated request contracts and role-scoped response projections. | Commit request and response DTO classes and their mapping code. Check that response fields match the caller's scope. |
| Three-tier architecture | `HarvestBridge` (Presentation), `HarvestBridge.BLL` (Business Logic), and `HarvestBridge.DAL` (Data Access). | Trace an endpoint from its controller through a business service to EF Core data access. Show the project references and tier folders in `HarvestBridge.slnx`. |
| At least two models per user | The role and team-member mappings below identify candidate business models. | Implement the entities, migrations and relationships. Confirm whether the instructor expects two direct user foreign keys, since bay access follows provider membership. |
| Complete Postman collection | The HTTP contracts and acceptance guide specify routes and expected results. | Commit an importable collection, setup instructions, role-session variables, positive and negative assertions, and run evidence. |
| API documentation in Notion (optional) | GitHub hosts the planned HTTP contracts. | If a Notion page is created, link it from the README and document the implemented routes. |

See the [architecture](architecture.md), [database design](database-and-confirmation.md), [API contracts](contracts.md) and [acceptance scenarios](acceptance.md).

## Two models per participant role

| Role | Planned business models | User link |
| --- | --- | --- |
| Farmer | `market.Lots`, `sales.QuoteLines` | `FarmerId` identifies the listing owner and the frozen quote source. |
| Buyer | `market.Requests`, `sales.Orders` | `BuyerId` identifies the owner. |
| Coordinator | `sales.Plans`, `logistics.Trips` | `CoordinatorId` identifies the assignee. |
| TransportOperator | `logistics.FareOffers`, `logistics.HandlingEvents` | `ApprovedBy` and `ActorId` record the operator. |
| StorageOperator | `logistics.Bays`, `logistics.HandlingEvents` | Bay access follows `ProviderStaff`. `ActorId` records intake or release. |
| Driver | `logistics.Trips`, `tracking.Sessions` | `DriverId` links both records. |

If the requirement is assessed per team member, Mahir owns `Plans` and `QuoteVersions`, Rafayet owns `Lots` and `Requests`, Ahnaf owns `Trips` and `Bays`, and Chinmay owns `Payments` and `Receipts`. See the [module handoffs](team-workflow.md#next-work-by-owner) for ownership and test evidence.

## Postman coverage

1. Set the HTTPS base URL and create isolated sessions for the six roles using synthetic accounts. Bootstrap a CSRF token and refresh it after login. Keep credentials and session tokens out of committed files.
2. Cover Auth, Marketplace, Plans and Orders, Logistics and Storage, Driver Tracking, and Settlement. Capture generated IDs and ETags. Supply required idempotency keys for commercial commands.
3. Run Appendix A from listings and requests through pooled quote acceptance, confirmation, advances, collection, storage, dispatch, receiving and both receipt formats. Check final balances of BDT 43,250 and BDT 28,800.
4. Check direct and linked authorization denials, stale and missing ETags, replay, quote revisions, capacity failure and tracking privacy. Verify transactional rollback and concurrency in the SQL Server integration suite.
5. Export the collection and document how to load fixtures, execute requests and compare results.
