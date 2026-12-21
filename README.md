# FarmerFriendly

FarmerFriendly is a Web API and portal for an agricultural cooperative in Bangladesh. Several farms sell their produce together, and several buyers share one truck, so each buyer pays only their share of the transport.

A farmer lists a lot of produce. A buyer asks for a quantity and a delivery window. The cooperative's coordinator matches the two, books a truck and any storage, and sends each buyer a quote. When every buyer accepts, the coordinator confirms all the orders at once.

## Technology

| Part | Built with |
| --- | --- |
| Web API | ASP.NET Core 10, C# |
| Login and permissions | ASP.NET Core Identity with secure cookies |
| Data access | Entity Framework Core 10, SQL Server |
| Portal | Next.js, React, TypeScript |
| Tests | xUnit integration tests, Postman collections |

## Architecture

The backend is a three-tier Web API. Each tier is its own project and calls only the tier below it.

```mermaid
flowchart TD
    Users["Farmer · Buyer · Coordinator · Operators · Driver · Admin"] --> Portal["Portal<br/>Presentation/Portal"]
    Postman["Postman or another client"] -->|"HTTPS, JSON"| API
    Portal -->|"HTTPS, JSON"| API

    subgraph T1["Tier 1 · Presentation"]
        API["Web API controllers<br/>Presentation/Api"]
    end
    subgraph T2["Tier 2 · Business Logic"]
        BLL["Services, rules and DTOs<br/>BusinessLogic"]
    end
    subgraph T3["Tier 3 · Data Access"]
        DAL["Repositories and models<br/>DataAccess"]
    end

    API --> BLL --> DAL --> DB[("SQL Server")]
```

| Tier | Folder | What it does | What it must not do |
| --- | --- | --- | --- |
| Presentation | `Presentation/Api` | Receives HTTP requests, checks the login and role, calls one service and returns JSON | Contain business rules or use a repository |
| Business Logic | `BusinessLogic` | Applies the rules, checks who owns a record, calculates prices, maps models to DTOs | Query the database or know about HTTP routes |
| Data Access | `DataAccess` | Holds the models, queries, locks, saves and transactions | Decide business rules |

[`ThreeTierArchitectureTests`](tests/) checks these rules on every test run. It fails if a service uses Entity Framework directly or a controller asks for a repository.

### How one request travels

This is what happens when a transport operator adds a vehicle.

```mermaid
sequenceDiagram
    participant C as Portal or Postman
    participant P as Controller
    participant B as Service
    participant D as Repository
    participant S as SQL Server

    C->>P: POST /api/v1/vehicles
    P->>P: Check session, CSRF token and role
    P->>B: CreateVehicleAsync(input, actor)
    B->>B: Check the values
    B->>D: Does this operator work for the provider?
    D->>S: Query
    B->>D: Add vehicle and save
    D->>S: Insert in one transaction
    B-->>P: Vehicle details
    P-->>C: 201 Created
```

### Project layout

```text
Presentation/
  Api/              Web API
    Controllers/    HTTP endpoints for each module
    Http/           error format, session and permission checks
    Program.cs      startup
  Portal/           Next.js portal
BusinessLogic/
  Services/         business rules for each module
  DTOs/             request and response shapes
DataAccess/
  Repositories/     queries, saves, locks and transactions
  Model/            entities
  EF/               database context and mappings
  Migrations/       database changes
tests/              integration tests
docs/               detailed design, API contracts and Postman collections
```

### Modules

Every module runs through all three tiers.

| Module | What it covers | Main routes under `/api/v1` | Owner |
| --- | --- | --- | --- |
| Identity | Registration, login, roles, admin participant management | `/auth`, `/admin/participants` | Mahir |
| Sales | Request claims, shipment plans, quotes, confirmation, cancellation | `/plans`, `/quote-versions`, `/orders` | Mahir |
| Marketplace | Farmer lots, public catalogue, buyer requests, stock | `/lots`, `/requests` | Rafayet |
| Logistics | Vehicles, trips, fares, storage bays, collection, dispatch | `/vehicles`, `/trips`, `/storage-bays`, `/order-lines` | Ahnaf |
| Tracking | Location shared by the driver during a trip | `/driver/trips`, `/tracking-sessions` | Ahnaf |
| Settlement | Payments, receipts, disputes, HTML and CSV export | `/orders/{id}/payments`, `/receipts`, `/disputes` | Chinmay |

Modules work together through interfaces in the business tier. Confirming a plan changes orders, stock, the truck and storage in one transaction. If any of them has too little left, nothing is saved.

## How it works

```mermaid
flowchart LR
    A["Farmer lists a lot"] --> C["Coordinator claims the request and builds a plan"]
    B["Buyer sends a request"] --> C
    C --> D["Transport operator approves the fare"]
    D --> E["Coordinator sends quotes"]
    E --> F["Every buyer accepts"]
    F --> G["Coordinator confirms the orders"]
    G --> H["Advance is paid and produce is collected"]
    H --> I["Storage, if booked"]
    I --> J["Dispatch and driver tracking"]
    H --> J
    J --> K["Buyer records what arrived"]
    K --> L["Receipt and final payment"]
```

| Role | Can do |
| --- | --- |
| Farmer | List, edit and withdraw their own lots |
| Buyer | Browse lots, send requests, accept quotes, record deliveries, open disputes |
| Coordinator | Claim requests, plan shipments, send quotes, confirm or cancel, record payments, see the truck's location |
| Transport operator | Add vehicles, publish trips, approve fares, record collection, dispatch and completion |
| Storage operator | Approve handling profiles, publish bays and daily space, record intake and release |
| Driver | See assigned trips and share their location during a trip |
| Admin | Create coordinator accounts, activate or deactivate participants |

**Example.** Two buyers order 500 kg and 300 kg from three farms. One truck carries both orders for BDT 4,000, split by weight: BDT 2,500 and BDT 1,500. The [acceptance guide](docs/acceptance.md) follows this shipment to the final receipts.

### Built-in protections

- **Login:** session cookies are HTTPS-only and hidden from scripts. Every change needs a CSRF token in the `X-CSRF-TOKEN` header.
- **Permissions:** the API checks the role first, then whether the record belongs to that user. A buyer never sees another buyer's order or the truck's location.
- **Safe retries:** sending the same `Idempotency-Key` twice returns the first result, so an order or payment is never made twice.
- **No lost edits:** editing needs the record's latest version in `If-Match`. An outdated version is rejected.
- **Errors:** every error uses the same JSON format with a stable `code`.

## Run the project

You need the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) at the version in `global.json`, and Node.js 22 or later. Run these commands from the repository root.

**Run the tests.** They use temporary data, so no database setup is needed.

```sh
dotnet tool restore
dotnet test
```

**Start the API.** Set your connection string first by following the [database connection guide](docs/windows-sql-server.md).

```sh
dotnet run --project Presentation/Api --launch-profile https
```

The API runs at `https://localhost:7062`. Open [`/openapi/v1.json`](https://localhost:7062/openapi/v1.json) for the full list of routes.

**Start the portal** in a second terminal, then open [localhost:3000](http://localhost:3000).

```sh
cd Presentation/Portal
npm ci
npm run dev -- --hostname localhost --port 3000
```

To look around without a database or an account, choose a role under **Explore workspaces**. These previews use sample data and save nothing.

**Create accounts.** Farmers and buyers register themselves. Other roles are created from the command line, which asks for the first password. Operators and drivers also need `--provider-id`.

```sh
dotnet run --project Presentation/Api --launch-profile https -- provision-participant \
  --role Coordinator --email 'coordinator@example.test' --display-name 'Cooperative Coordinator'
```

## Test with Postman

Import the collections in [`docs/postman`](docs/postman/). The [Sales guide](docs/postman/README.md) covers requests, quotes and orders. The [Logistics guide](docs/postman/Ahnaf-README.md) covers a full delivery from vehicle to receipt.

## Recent implementation updates

- Services use module-specific static mappers and named response DTOs.
- Portal forms load active crop and grade options, with grades filtered by crop. Transport operators choose vehicles, drivers and storage profiles from provider-scoped options.
- The [complete Postman collection](docs/postman/FarmerFriendly.postman_collection.json) covers all 80 controller routes. Run `python3 docs/postman/check_routes.py` to check route coverage.

The latest local checks passed: `dotnet test` reported 255 passed and 9 opt-in tests skipped; `npm run build` succeeded.

## Database

The database and table details will be added here.

## More documentation

- [Architecture and access rules](docs/architecture.md)
- [API routes and contracts](docs/contracts.md)
- [Team workflow](docs/team-workflow.md)
- [Assignment checklist](docs/assignment-requirements.md)

The portal uses the Garden theme from [Hallmark](https://github.com/nutlope/hallmark). The trip map outline comes from [Natural Earth](https://www.naturalearthdata.com/).
