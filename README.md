# HarvestBridge

HarvestBridge helps a Bangladeshi agricultural cooperative sell on-hand produce from several farms and share a truck across buyers. A farmer lists a lot and its payment terms. A buyer requests a quantity and delivery window. The cooperative coordinator finds compatible lots, prices the freight and any storage, and sends each buyer their own quote. Only the assigned coordinator can turn the buyers’ acceptances into confirmed orders.

**API status.** The API supports accounts, shipment planning, quotes, orders and settlement. The EF migrations create the Identity, Sales and Settlement schemas on SQL Server. The settlement module records payment evidence, issues immutable receipts and exports HTML and CSV. Workflow tests supply synthetic Marketplace and Logistics records. [Team handoff](docs/team-workflow.md#mahir--platform-identity-and-sales)

## Start here if you’re on the team

Create your feature branch from `origin/Mahir` and target `Mahir` in your pull request. Follow the [team quick start](docs/team-workflow.md#quick-start) to run the existing tests, connect to the shared SQL Server and find the implementation guide for your module.

## Run the API

HarvestBridge follows the course’s Tier_B project structure. `Presentation/` contains the ASP.NET Core API and Next.js portal. `BusinessLogic/` contains services and DTOs, and `DataAccess/` contains EF Core models, repositories, and migrations. [Project layout](docs/architecture.md#repository-layout)

Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) at the version in `global.json` or a later patch in its feature band. From the repository root, restore the pinned EF tool and run the integration tests.

```sh
dotnet tool restore
dotnet test HarvestBridge.slnx
```

For the shared course database, follow the [Windows VM and SQL Server setup](docs/windows-sql-server.md). Each developer uses a named SQL login and sets `ConnectionStrings:HarvestBridge` in their local .NET User Secrets. Mahir applies migrations with the separate migration login. After connecting to the database, start the API with HTTPS.

```sh
dotnet run --project Presentation/Api/HarvestBridge.csproj --launch-profile https
```

The API listens at `https://localhost:7062`. `GET /api/v1/health/ready` checks the database connection, applied migrations and required seed data. To test accounts in Postman, call `GET /api/v1/auth/session`, retain its cookies, and send the returned `csrfToken` as the `X-CSRF-TOKEN` header on account POSTs. Fetch a fresh session after login or logout. [Account request and response contracts](docs/contracts.md#accounts-and-coordinator-endpoints)

Farmers and buyers can register through the API. A deployment operator can create a verified coordinator with the command below. It prompts for the initial password. The connecting database principal must belong to `db_owner` or the deployment-managed `HarvestBridgeProvisioner` role with the necessary data permissions. Transport operators, storage operators and drivers also require `--provider-id` and the Logistics membership adapter.

```sh
dotnet run --project Presentation/Api/HarvestBridge.csproj --launch-profile https -- provision-participant \
  --role Coordinator --email 'coordinator@example.test' --display-name 'Cooperative Coordinator'
```

Run the same command with `--role Admin` and a separate email to provision a portal administrator. After applying the Admin role migration, sign in through the portal and open **Participants**. Admins can create Coordinator accounts and activate or deactivate participants in their cooperative. Deactivation ends existing sessions. Deployment operators provision Admin accounts.

The Postman collection follows a two-buyer shipment from request claims to orders on a database with the integrated modules. The automated tests exercise the sales workflow with isolated fixtures, including buyer-specific access, exact BDT amounts, capacity failures and replay of the original confirmation. [Postman collection and test setup](docs/postman/README.md)

## Run the portal locally

Keep the API running on its HTTPS profile. In a second terminal, open `Presentation/Portal` and start the Next.js development server. On this project’s Mac, Node 26 loads the public ASP.NET development certificate for the loopback API connection.

```sh
cd Presentation/Portal
npm ci
npm run dev -- --hostname localhost --port 3000
```

Open [the cooperative workspace](http://localhost:3000). Sign in as a provisioned coordinator to claim requests, prepare plans, issue quotes and confirm shipments. A buyer can look up quotes for their own request, accept a version and view their orders. A fresh development database starts with empty lists.

### Demo sign-ins

Use these accounts when the portal is connected to the shared course database.

| Role | Email | Password |
| --- | --- | --- |
| Farmer | `demo.farmer@example.test` | `Demo-9igCsvM3iGeQbQ3sQ-oMpA-4!` |
| Buyer | `demo.buyer@example.test` | `Demo-TCl8eyX3ASKvg6zkD_vI0A-4!` |

### Review the six workspaces

You can run the portal alone and select a role under **Explore workspaces**. The read-only previews use local examples from [the shared shipment](docs/acceptance.md) at different stages. They work without an account or database. They make no API calls, save no changes and never access device location. Select **Exit preview** to return to the live portal.

| Workspace | What to try |
| --- | --- |
| [Farmer](http://localhost:3000/?preview=Farmer#lots) | Review stock, edit pickup windows and set payment terms. |
| [Buyer](http://localhost:3000/?preview=Buyer#market) | Filter lots, draft a request, compare quote lines and inspect receiving forms under Orders. |
| [Coordinator](http://localhost:3000/?preview=Coordinator#requests) | Review requests, prepare quotes, inspect payments under Orders and open a dispatched trip under Transport to see the sample map. |
| [Transport operator](http://localhost:3000/?preview=TransportOperator#trips) | Open a trip to inspect fares and the collection manifest. |
| [Storage operator](http://localhost:3000/?preview=StorageOperator#storage) | Review bay capacity, expected arrivals and intake checklists. |
| [Driver](http://localhost:3000/?preview=Driver#driving) | Review assigned trips and when location sharing is available. |

**Integration status.** Live workflows require the [Marketplace and Logistics modules](docs/team-workflow.md). Settlement shares the API login and Sales order data. Receiving and advance clearance depend on Logistics for recorded dispatch, receipt and collection evidence. The team can run those paths with the [settlement integration fixture](docs/settlement.md#test-the-integration) while the real adapters are being connected.

The portal uses the Garden theme from [Hallmark](https://github.com/nutlope/hallmark) with the project's photographs. The trip map uses a simplified [Natural Earth](https://www.naturalearthdata.com/downloads/10m-cultural-vectors/10m-admin-1-states-provinces/) outline stored locally.

## Assignment requirements

The submission requires a Web API with authentication and authorization, DTOs and mapping, three tiers, at least two models per user, and a complete Postman collection. Notion API documentation is optional. The [assignment checklist](docs/assignment-requirements.md) explains the implementation and test evidence to submit.

## A delivery the system must support

Three farmers list 400, 300 and 200 kg of tomatoes at BDT 100/kg. Two buyers request 500 and 300 kg. One truck can carry the combined 880 kg gross load and 40 crates. The BDT 4,000 fare splits into BDT 2,500 and BDT 1,500 by booked net weight. Only the second buyer needs overnight storage.

Both buyers accept their own line prices, sources, payment terms and charges. In one SQL Server transaction the coordinator confirms both orders, allocates 800 kg, reserves the truck and books the second buyer’s storage. A shortage on any storage day rolls back the entire plan. The unsold 100 kg remains available.

The coordinator records any required produce or freight advance before collection. Operators record physical handoffs. The assigned driver can share a position during the active trip. Buyers see their own milestones and record what arrived and what they accepted. Settlement uses accepted produce, fixed quoted charges and payments already recorded. The worked example ends with BDT 43,250 due from buyer A and BDT 28,800 from buyer B. [Reproduce the demonstration](docs/acceptance.md)

## Find your assignment

| Member | Build and deliver | Start here |
| --- | --- | --- |
| **Mahir · integrator** | Shared host and database migrations, all login and authorization, coordinator planning, versioned quotes, confirmations, cancellations, cross-module testing and final merges | [Platform and access](docs/architecture.md) · [Coordinator and database design](docs/database-and-confirmation.md) |
| **Rafayet · marketplace** | Implement lots and buyer requests, then connect claims and stock allocation to Sales. | [Marketplace implementation guide](docs/marketplace.md) |
| **Ahnaf · logistics** | Implement provider, trip and bay-day operations, then connect reservations, physical handoffs and driver tracking. | [Logistics implementation guide](docs/logistics.md) |
| **Chinmay · settlement** | Verify the merged payments, receipts and exports with Ahnaf’s live dispatch and receiving adapter. | [Settlement follow-up](docs/settlement.md#start-here) |

## Team references

| When you need to… | Read |
| --- | --- |
| Place a controller, policy, service, mapping or portal screen | [Architecture, roles and repository layout](docs/architecture.md) |
| Follow a record from listing to order, or implement a safe retry | [SQL Server model and confirmation transaction](docs/database-and-confirmation.md) and the owning module’s handoff above |
| Call an endpoint or connect your module to another owner | [HTTP and integration contracts](docs/contracts.md) |
| Start a branch, prepare a migration change or hand a PR to Mahir | [Team workflow and merge order](docs/team-workflow.md) |
| Check the case-study rules, balances and quality targets | [Acceptance scenarios](docs/acceptance.md) |

## Project basis

The requirements come from the 25 November 2026 revision of the Group 9 *HarvestBridge* case study, especially §§0–9 and Appendix A. The planned implementation uses the requested .NET 10 SDK, ASP.NET Core 10 Web API, EF Core 10 and Microsoft SQL Server. The React/TypeScript portal, six participant roles, single cooperative and transaction-safe layered monolith carry over from the study. The four people above are the implementation team. The first milestone is Mahir’s shared foundation and contracts, followed by three independently reviewable module branches.
