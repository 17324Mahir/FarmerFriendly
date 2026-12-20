# Ahnaf’s Logistics and Tracking collection

Import [`HarvestBridge.Ahnaf.postman_collection.json`](HarvestBridge.Ahnaf.postman_collection.json) into Postman. It contains **88 ordered endpoint requests in 13 folders**. Authentication bootstrap, role changes and CSRF refreshes add supporting HTTP requests during a run.

The collection uses the real Marketplace, Sales, Logistics, Tracking and Settlement services. It creates synthetic stock, capacity, quotes, orders, physical custody records and a payment record. Use a disposable development database, or run the isolated automated fixture below. The collection does not delete its records afterward.

## Run the isolated automated fixture

From the repository root, restore the repository’s pinned SDK tools and dependencies first:

```sh
dotnet tool restore
dotnet restore HarvestBridge.slnx
```

Then run the opt-in test. npm makes Newman available to the test process for this command:

```sh
HARVESTBRIDGE_RUN_AHNAF_POSTMAN=1 npm exec --yes --package=newman@6.2.3 -- \
  dotnet test tests/HarvestBridge.IntegrationTests \
  --filter FullyQualifiedName~LogisticsPostmanTests \
  --logger 'console;verbosity=detailed'
```

`LogisticsPostmanTests` starts the real API on a random loopback HTTPS port, provisions synthetic participants and provider memberships in an isolated SQLite database, and injects a temporary Newman environment. It supplies the fixture certificate through `--ssl-extra-ca-certs`, keeps certificate verification enabled, and removes the temporary environment, certificate and report after execution. It does not connect to the shared Azure SQL Server.

The runner uses `--delay-request 1200 --bail`, with a seven-minute process timeout. The delay keeps repeated role changes within the API’s login rate limit. A failed assertion stops the run. An unset `HARVESTBRIDGE_RUN_AHNAF_POSTMAN` causes this test to be reported as skipped; an ordinary `dotnet test` run alone does not demonstrate that the exported collection ran.

This fixture exercises the HTTP workflows against SQLite. It does not establish SQL Server locking, migration, query-plan or contention behavior. Keep the SQL Server integration and migration checks as separate verification steps, using their documented disposable test databases.

## Prepare a manual development run

### 1. Start the integrated API

Use the project’s HTTPS launch profile:

```sh
dotnet dev-certs https --trust
dotnet run --project Presentation/Api/HarvestBridge.csproj --launch-profile https
```

The default collection URL is `https://localhost:7062`. `GET /api/v1/health/ready` must return HTTP 200 on the intended database before beginning the workflow. A deployed SQL Server database needs the reviewed Logistics/Tracking migration and the application database permissions. Follow [the SQL Server setup guide](../windows-sql-server.md) for the connection string, certificate and SSH tunnel; keep the connection string in local .NET User Secrets.

Use the database owner’s migration process for the shared database. Importing this collection neither applies EF migrations nor provisions privileged accounts.

### 2. Provision the required participants

All participants must be active in the same pilot cooperative. Each account has the single role shown below.

| Collection prefix | Required role | Membership or assignment |
| --- | --- | --- |
| `farmer` | `Farmer` | Owns the lot created during the run. |
| `buyer` | `Buyer` | Owns both requests and their orders. |
| `coordinator` | `Coordinator` | Trusted coordinator assigned to the transport provider’s new trips. |
| `transport` | `TransportOperator` | Member of `transportProviderId`. |
| `storage` | `StorageOperator` | Member of `storageProviderId`. |
| `driver` | `Driver` | Member of the same provider as `transport`. |
| `otherTransport` | `TransportOperator` | Member of a different active transport provider, with no membership in `transportProviderId`. |
| `otherCoordinator` | `Coordinator` | A different coordinator who is not assigned to either new trip. |

Farmers and buyers can use public registration. A deployment operator uses `provision-participant` for Coordinator, TransportOperator, StorageOperator and Driver accounts. For example, the following command prompts for the initial password; the address is a placeholder for your own test account:

```sh
dotnet run --project Presentation/Api/HarvestBridge.csproj --launch-profile https -- \
  provision-participant --role TransportOperator \
  --email 'transport@example.test' --display-name 'Test transport operator' --provider-id 1
```

Use the corresponding role and provider for storage and drivers. Omit `--provider-id` for coordinators. Provisioning requires the deployment database principal described in the project README; running the normal application with a restricted login does not grant that permission.

If the provisioning login relies on `HarvestBridgeProvisioner` rather than `db_owner`, the database owner must add the provider-table permissions listed in the [Logistics migration handoff](../ahnaf-logistics-handoff.md#migration-and-shared-sql-server-handoff). The original bootstrap grants that role Identity access only; provider lookup and membership insertion need the additional grants after migration.

Because the negative tests require a second coordinator, configure which active coordinator owns trips for the tested transport provider. For provider `1`, the server-side configuration key is:

```text
Logistics:CoordinatorByProvider:1
```

Its value is the trusted coordinator’s integer Identity user ID. It can be stored in the API project’s User Secrets, using the actual ID supplied by the deployment operator:

```sh
dotnet user-secrets set 'Logistics:CoordinatorByProvider:1' '<coordinator-user-id>' \
  --project Presentation/Api/HarvestBridge.csproj
```

Replace the placeholder before running this command. The server verifies that the configured account is an active coordinator in the same cooperative. The trip request body does not choose a coordinator. If the mapping is absent and multiple active coordinators exist, trip publication correctly returns `409 coordinator_assignment`.

The standard migrated seed data uses transport provider `1`, storage provider `3`, crop `1` and grade `2`. Grade `2` is the seeded grade for crop `1`; do not substitute grade `1`. Verify the IDs against your own database if its seed data differs.

### 3. Fill a private local Postman environment

Every credential value in the exported collection is deliberately empty. Set the following in your local environment, rather than editing and sharing the collection’s defaults:

| Variable | Value |
| --- | --- |
| `baseUrl` | Your HTTPS API origin, without a trailing slash; default `https://localhost:7062`. |
| `transportProviderId` | Active provider used by the transport operator and driver; default `1`. |
| `storageProviderId` | Active provider used by the storage operator; default `3`. |
| `cropId` | Published crop; default `1`. |
| `gradeId` | Grade belonging to that crop; default `2`. |
| `farmerEmail`, `farmerPassword` | Farmer credentials. |
| `buyerEmail`, `buyerPassword` | Buyer credentials. |
| `coordinatorEmail`, `coordinatorPassword` | Assigned coordinator credentials. |
| `transportEmail`, `transportPassword` | Transport operator credentials. |
| `storageEmail`, `storagePassword` | Storage operator credentials. |
| `driverEmail`, `driverPassword` | Driver credentials. |
| `otherTransportEmail`, `otherTransportPassword` | Different provider’s transport operator credentials. |
| `otherCoordinatorEmail`, `otherCoordinatorPassword` | Unassigned coordinator credentials. |

Leave `driverId`, `coordinatorId` and `runNowUtc` blank in an ordinary manual run. The scripts derive actor IDs from verified sessions, capture business IDs and ETags from API responses, and calculate service dates from the current clock. A nonblank `runNowUtc` is only for a fixture in which **all** server clocks have been deliberately set to that same time.

Do not create local environment variables for generated IDs, ETags, command keys, dates or the CSRF token: environment values override the generated collection values and can make a later request use stale state. Do not export populated private credential environments or cookie jars into the repository.

Keep Postman’s cookie jar enabled. Retain certificate verification and trust the development API certificate in the client. The SQL Server certificate used for the SSH-tunnel connection is separate from the HTTPS certificate used by Postman.

### 4. Run all folders in order

Use Collection Runner with a **1,200 ms request delay**, one iteration and the private environment. Start at folder 1 every time. It creates a fresh short run identifier, registration/profile/bay labels, command keys and service dates. Existing database records remain untouched; the new run creates its own records.

The scripts fetch `/auth/session`, log out when the next request needs another account, log in using that actor’s environment values, and refresh CSRF after each identity change. Every unsafe business request carries the current CSRF token. Commercial mutations carry UUID command keys; GPS uploads instead use their natural per-session sample UUID.

The service day is calculated in Dhaka time. Pickup spans the current local day; delivery spans the following local day. Storage is booked from today inclusive to tomorrow exclusive, so the actual intake occurs on a booked day. Avoid starting a manual run immediately before Dhaka midnight; restart with a fresh first request if the service date changes mid-run.

For a manually running API, Newman can use your local environment file and trusted development certificate:

```sh
npm exec --yes --package=newman@6.2.3 -- newman run \
  docs/postman/HarvestBridge.Ahnaf.postman_collection.json \
  --environment /absolute/path/to/private-environment.json \
  --ssl-extra-ca-certs /absolute/path/to/development-api-certificate.pem \
  --delay-request 1200 --timeout-request 15000 --timeout-script 30000 --bail
```

Those environment and certificate paths are placeholders. Keep the environment outside the repository. The automated fixture command is easier when you only need repeatable evidence that the workflow works.

## What the collection demonstrates

### Scenario A: deliver, receive, settle and stop sharing

The farmer publishes **400,000 g** at **BDT 80.00 per kilogram**, using `CashOnDelivery` and ventilated crates. The buyer requests **100,000 g**. The coordinator quotes **110,000 g gross**, **five crates**, **BDT 1,000.00 freight** and **one BDT 100.00 storage day**.

The first trip has **1,000,000 g / 50 crates** of capacity. Confirmation leaves **890,000 g / 45 crates** free. Storage intake uses the exact booked profile’s checklist. Storage release restores the bay-day’s **500,000 g / 20 crates**. The transport operator dispatches only after collection and storage release are complete.

The assigned driver explicitly starts location sharing. The collection uploads a synthetic coordinate, replays it, tries to reuse its UUID with changed coordinates, and submits an older capture. The assigned coordinator receives the newest eligible capture. An unrelated coordinator and the buyer receive 403. The buyer then issues a receipt from real persisted dispatch evidence. The driver stops sharing, old-sample replay is rejected, and the coordinator’s next position response is exactly `{"available":false}`.

The receipt accepts the whole 100 kg, yielding **BDT 8,000.00 produce + BDT 1,000.00 freight + BDT 100.00 storage = BDT 9,100.00**. The coordinator records an equally sized synthetic delivery payment, giving zero balance, and the operator completes the trip.

### Scenario B: cancel collected produce and physically return it

A fresh trip uses the same vehicle after the first trip is completed. A second request reserves another **100,000 g** from the original lot, with **110,000 g gross / five crates**, BDT 1,000.00 freight and no storage.

The operator collects the second consignment. The coordinator cancels the Sales plan while the produce remains in transport custody. The operator records physical return to the farmer. Replaying that same command returns the original milestone without restoring inventory or capacity twice.

The collection verifies the second trip is back to **1,000,000 g / 50 free crates**, its committed fare is **BDT 0.00**, and the original lot has **300,000 g available**. That is the original 400 kg minus the first delivered 100 kg; the returned second 100 kg is restored exactly once. The coordinator cancels the now-empty second trip and verifies the Sales plan is finalized as `Cancelled`.

### Expected negative responses

| Check | Expected result |
| --- | --- |
| Create trip without an `Idempotency-Key` | 400. |
| Publish unsupported storage handling factory | 400. |
| Edit trip using a stale ETag | 412. |
| Create bay-day without a precondition | 428. |
| Repeat bay-day creation with `If-None-Match: *` | 412. |
| Read manifest as another provider | 403. |
| Intake before collection, or release before intake | 409. |
| Dispatch before collection | 409. |
| Physically return a consignment before cancellation | 409. |
| Intake using a different profile | 409. |
| Reuse a GPS sample UUID with changed coordinates | 409. |
| Read GPS as another coordinator or buyer | 403. |
| Replay a GPS sample after consent ends | 409. |

Successful command replays preserve the original resource IDs. Creation responses such as confirmation change from first-write 201 to authorized replay 200. Matching GPS duplicates return 200 and preserve the original receive timestamp; a new accepted sample returns 201. The tests check that coordinate fields do not appear in ordinary manifests, orders, milestones and settlement responses.

## Debugging a failed run

Read the **first** failed request and its Problem Details response. A missing private credential stops authentication setup. A 403 usually identifies an incorrect role, provider membership or trip assignment. `coordinator_assignment` on trip creation means the trusted server mapping is missing or invalid. A 412 after manually repeating a request means its ETag is stale; normal collection execution already refreshes it at the required points, including after fare approval and buyer acceptance.

A 429 during login indicates the run switched accounts too quickly; keep the 1,200 ms delay and wait for the current rate-limit window before restarting. Do not weaken the application’s rate limiter to make the demonstration pass. A 409 at storage intake after midnight can indicate that the physical date is no longer the booked service day.

If a run fails halfway, correct the cause and run from folder 1 with fresh labels. A previously confirmed or collected record is durable business history. Reusing only some stored variables from an earlier attempt can point a new command at an old plan, completed trip or ended tracking session.

## Related project documentation

- [Logistics responsibilities, lifecycle and tracking rules](../logistics.md)
- [Shared HTTP and identity contracts](../contracts.md)
- [Marketplace handoff](../rafayet-marketplace-handoff.md)
- [Settlement rules and endpoints](../settlement.md)
- [SQL Server connection and deployment setup](../windows-sql-server.md)
- [Existing Mahir collection](README.md)
