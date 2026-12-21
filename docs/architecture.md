# Architecture and access control

Mahir owns the application host, login, authorization policies, coordinator workflows, integration tests and production of every EF migration. Each feature owner delivers their API handlers, domain rules, mappings, portal views and tests. A team member’s GitHub permissions and a participant’s marketplace role are independent.

## Runtime and boundaries

Deploy the React/TypeScript portal and ASP.NET Core 10 API behind one HTTPS origin. The driver uses the mobile portal in the foreground and grants browser location permission. The API uses EF Core 10 with the SQL Server provider against one private SQL Server writer. Pilot scope is one cooperative, several farmers and buyers, two transport providers and two storage operators. One request to confirm a truckload may change several modules’ records under one local database transaction.

```mermaid
flowchart LR
    P["Farmers, buyers and cooperative staff"] --> UI["React portal"]
    D["Driver's phone"] --> UI
    UI -->|HTTPS JSON| API["FarmerFriendly · Presentation"]
    API --> BLL["HarvestBridge.BLL · Business Logic"]
    BLL --> DAL["HarvestBridge.DAL · Data Access"]
    DAL --> DB[("SQL Server")]
```

All endpoints pass through Mahir’s Identity and policy configuration. Separate queries supply the public catalogue, a buyer’s order milestones, and the assigned coordinator’s private location view. The business records, authorization checks and server-side amounts are authoritative across all portal screens.

| Tier | Responsibility | Example |
| --- | --- | --- |
| Presentation | Validate wire shape and CSRF token, authenticate, apply policy and call one use case. Map result to a documented response. | A buyer accepts an identified quote version using their session. |
| Business Logic | Apply resource access and business rules, produce DTOs, and coordinate use cases across modules. | Confirmation rechecks every buyer acceptance and reserves all resources in one unit of work. |
| Data Access | Provide the shared EF Core context, repositories, mappings, migrations, and transaction handling. | SQL Server locks guard order and capacity updates. |

Use the case study’s patterns where they solve a concrete problem. Rafayet’s **Builder** creates a validated immutable harvest draft and keeps publication separate from catalogue queries. Mahir applies **dependency inversion** to shipment confirmation through an allocation transaction interface. Ahnaf’s **Abstract Factory** pairs an eligibility check and an intake checklist for the same storage profile and version. Chinmay’s **Factory Method** supplies HTML and CSV creators for one immutable receipt. These choices support SRP, DIP and OCP in the original teaching examples.

## Repository layout

The .NET projects follow the course’s Tier_B structure. The Web API in `Presentation/Api/` references `HarvestBridge.BLL` in `BusinessLogic/`, which references `HarvestBridge.DAL` in `DataAccess/`. `Program.cs` registers the business tier, and the business tier registers data access. The Next.js portal in `Presentation/Portal/` calls the Web API. [Tier_B reference](https://github.com/hamid-aiub/.Net_B_Fall_26-27/tree/main/Tier_B)

```text
HarvestBridge.slnx
Presentation/
  Api/
    HarvestBridge.csproj         ASP.NET Core Web API
    Program.cs                   host and middleware
    Controllers/                 versioned HTTP endpoints
  Portal/
    src/app/                     Next.js pages and layouts
    src/lib/api.ts               API requests and session/CSRF handling
    src/features/                portal views by feature
BusinessLogic/
  HarvestBridge.BLL.csproj
  DependencyInjection.cs
  DTOs/                          request and response contracts
  Services/                      Identity, Sales and Settlement use cases
DataAccess/
  HarvestBridge.DAL.csproj
  DependencyInjection.cs
  EF/                            shared context and entity mappings
  Model/                         persisted entities
  Migrations/                    SQL Server migration history and snapshot
  Repositories/                  queries, writes, locks and command transactions
tests/
  HarvestBridge.IntegrationTests/ isolated HTTP workflows and SQL Server opt-ins
docs/                            design and acceptance scenarios
```

Place each feature’s endpoints in `Controllers`, use cases and DTOs in the BLL, and entities, EF mappings, and repositories in the DAL. Use module contracts for cross-feature handoffs. Each owner configures their own entities on one scoped `HarvestBridgeDbContext`. Schema names distinguish owners inside one database. A shared transaction may call several owners’ adapters on that same context and connection. Adapters return typed facts and errors and leave the commit to the command runner.

For `GET /api/v1/orders/{orderId}/settlement`, the controller calls the settlement service. The service checks order access and calculates the buyer’s balance using the records fetched by the settlement repository. [Controller](../Presentation/Api/Controllers/SettlementController.cs) · [Service](../BusinessLogic/Services/Settlement/SettlementService.cs) · [Repository](../DataAccess/Repositories/SettlementRepository.cs)

## Mahir’s Identity implementation

1. Use ASP.NET Core Identity with integer user/role keys and its password hashing, lockout and security-stamp support. Select Identity schema version 2 for the password/cookie pilot in both runtime and design-time configuration. Seed the six fixed role names and the pilot cooperative idempotently. The initial operator responsible for provisioning uses a Mahir-owned, access-controlled deployment step. Configure secrets and initial credentials outside source control. [ASP.NET Core 10 Identity model](https://github.com/dotnet/aspnetcore/blob/release/10.0/src/Identity/EntityFrameworkCore/src/IdentityUserContext.cs)
2. Offer self-registration only for `Farmer` and `Buyer`. Derive cooperative membership server-side. Provision verified `Coordinator`, `TransportOperator`, `StorageOperator` and `Driver` accounts through the deployment administration path. Create provider staff membership with the matching operator/driver role. Limit one participant role per user in this pilot. There is no public role-edit or coordinator-signup action.
3. Use a secure, HttpOnly, same-origin Identity session cookie over HTTPS. Issue an antiforgery request token on the session/bootstrap surface and validate it on mutations, including login, registration and logout. Refresh the request token after identity changes. Return JSON 401/403 for API calls. Rate limit failed login and use a generic credential error. Share protected ASP.NET Core Data Protection keys and application name when running two API instances.
4. Resolve the current user and cooperative from the authenticated session. Recheck active account, current role and any staff membership, ownership or assignment needed for the operation. On role revocation, deactivation or reassignment, invalidate sessions as applicable and deny protected reads and writes immediately. Resource assignments are database facts and are checked again under the lock for transactional writes.
5. Publish resource policy handlers and a test-actor fixture for each role. The module owner supplies an authorized resource loader and invokes the shared policy on direct and linked routes. Use the same scope in list queries and exports. Return 401 to an anonymous caller and 403 for a forbidden existing resource with a generic body. Ensure response fields and logging cannot expose another buyer’s data, coordinates or precise pickup details to catalogue visitors.

| Role | Authorized scope | Server-side evidence |
| --- | --- | --- |
| Farmer | Publish own on-hand lots, edit or withdraw unsold stock | `Lots.FarmerId` matches the caller and the cooperative. |
| Buyer | Browse published lots, manage own open requests, accept own quote, view own order, record own receipt/dispute and export it | Follow request → buyer or order → buyer on every lookup, including a linked line ID. |
| Coordinator | Claim open requests, build and confirm assigned plans, record payments and resolve disputes | Match request/plan assignment and cooperative. Reading live GPS also requires active trip assignment. |
| TransportOperator | Manage own provider’s vehicles, offers and trips, record collection and dispatch | Active provider staff membership matches the trip, with custody and advance guards. |
| StorageOperator | Manage own provider’s bays and days, record intake and release | Match staff to the booked bay, handling profile and reservation. |
| Driver | Start/end sharing and submit fixes during own active trip | Current driver assignment, open session and eligible trip state checked on every fix. |

An anonymous visitor may browse the public catalogue and use account entry endpoints. Treat role claims as the first check. For example, a coordinator assigned to another truck cannot fetch its coordinates, and a buyer on the same truck cannot see another buyer’s lines. The end-to-end refusal matrix belongs to Mahir, with fixtures contributed by each module owner. [Acceptance scenarios](acceptance.md)

### Applying the resource policy

The business tier constructs a `ParticipantResource` from the stored cooperative, owner, assignment, or provider relationship and checks `resource.Allows(actor)`. For a transactional write, check the records read under the transaction's locks. HTTP handlers with a loaded resource can apply the same rule through `IAuthorizationService.AuthorizeAsync(User, resource, ParticipantResourcePolicy.Name)`. [HTTP policy](../Presentation/Api/Http/ParticipantResourcePolicy.cs) · [Business rule](../BusinessLogic/Services/Identity/ParticipantResource.cs)

Marketplace supplies the stored farmer or buyer ID. Logistics resolves a vehicle or bay's provider and loads the actor's matching staff row. Starting driver sharing requires current provider membership and assignment on a dispatched trip. Submitting a fix and reading live coordinates also require an open session matching the trip, driver, and assignment revision. The owning use case checks the caller's linkage, commercial state, consent, and custody.

The HTTP test matrix has 36 denial cases. The two quote acceptance routes contribute six on the Sales branch. The other 30 exercise Marketplace's direct and linked operations for reading, amending, or cancelling a request and editing or withdrawing a lot. Run those against the Marketplace endpoints when that module is integrated. [Authorization acceptance matrix](acceptance.md#authorization-evidence)

## Operation and growth

For a deployment with multiple API instances, set `DataProtection__KeyRingDirectory` to the same protected shared directory on each instance and `DataProtection__CertificateThumbprint` to the certificate installed for the API identity. All instances use the same application name to read session and antiforgery cookies. Local single-instance development uses the framework’s local key store.

Keep credentials out of the repository, use an encrypted connection to the private database, and separate migration credentials from the application identity. Include a correlation ID on errors and an actor/time audit for commercial transitions. GPS coordinates, session tokens and payment evidence stay out of general application logs. Provide a process liveness check and a database-backed readiness check. If the writer is unavailable, show the last known page state with its age and return a retryable error on a write.

Scale first by testing two stateless API instances against the same writer. If exports interfere with order latency, measure separating the renderer using only an authorized immutable receipt. If location traffic later dominates, measure extracting tracking with an authenticated assignment and trip-closure feed. Keep the inventory, accepted quotes and capacity reservation transaction together. [Measurable targets](acceptance.md)

Microsoft documents the resource check after loading an entity, and the cookie/request-token pair used for same-origin form and API submissions. [Resource-based authorization](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/resource-based?view=aspnetcore-10.0) · [Antiforgery in ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0)
