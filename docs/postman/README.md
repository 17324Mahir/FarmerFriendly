# Mahir’s API collection

Import `HarvestBridge.Mahir.postman_collection.json` in Postman and select a local environment. The collection uses HTTPS cookies and renews the CSRF token after each sign-in. Keep the cookie jar enabled. Use local environment values for `coordinatorEmail`, `coordinatorPassword`, `buyerAEmail`, `buyerAPassword`, `buyerBEmail` and `buyerBPassword`. Use the account that owns each request and the coordinator assigned to the trip.

## Run the Appendix A sequence

1. From the repository root, start the API with `dotnet run --project Presentation/Api/HarvestBridge.csproj --launch-profile https`. Set `baseUrl` if the port differs. The account requests cover session bootstrap, login, logout and optional public registration.
2. On an integrated development database, prepare the two open requests, three lots, trip and storage day described in [the acceptance fixture](../acceptance.md). Set the request, lot, trip and bay-day IDs and the two quoted request ETags in the collection variables. A new run needs fresh open requests.
3. Run folder 1 through **Create draft**. Have the transport operator approve the BDT 4,000 fare for that plan and trip. Set `fare` to the returned fare offer ID and continue with the remaining requests in folder 1.
4. Run folders 2–5 in order using the same collection variables. The scripts retain the issued quote/version IDs, ETags and order IDs. Confirmation replay uses the exact previous key and precondition. Buyer A’s two privacy checks expect HTTP 403.
5. To cancel an undispatched plan in folder 6, set `scenario` to `cancel`. To record a resolution for a dispatch or unresolved custody event, set `scenario` to `resolution` and supply the actual line ID and event kind as `evidenceLine` and `evidenceKind`. Each branch uses the latest plan ETag. The default `read-only` skips both writes in folder 6.
6. The optional public registration request uses a fresh `registrationEmail` and `registrationPassword` from the local environment when `registerPublic` is `true`.

The account endpoints run on the Identity schema. Planning, confirmation and order progress use Marketplace, Logistics and Settlement adapters. The automated HTTP tests use Marketplace with synthetic records and simulate Logistics. The Settlement suite also runs the real payment and receipt services. The deployed collection needs the corresponding real adapters and module resources.

## Automated evidence

To run the exported collection on your Mac before the other modules are available, run this command from the repository root. npm puts Newman on the test process's PATH for this run.

```sh
HARVESTBRIDGE_RUN_POSTMAN=1 npm exec --yes --package=newman@6.2.3 -- dotnet test tests/HarvestBridge.IntegrationTests --filter FullyQualifiedName~PostmanCollectionTests --logger 'console;verbosity=detailed'
```

The test starts the real API on a random loopback HTTPS port, seeds synthetic accounts and Appendix A data in SQLite, and gives Newman the temporary certificate and environment. It runs the collection twice with fresh databases. One run cancels before dispatch. The other supplies a simulated Logistics dispatch record and exercises the resolution endpoint. Both include public registration, confirmation replay, and buyer privacy checks. Each skips its mutually exclusive cancellation or resolution request. The test removes its temporary environment, report and certificate afterward.

Verified with Newman 6.2.3. Cancellation ran 51 HTTP requests and 84 assertions. Resolution ran 51 HTTP requests and 82 assertions. Both finished with zero failures.

```sh
dotnet test HarvestBridge.slnx
```

The sales tests exercise the real HTTP, session, CSRF, authorization, pricing and transaction code with synthetic participants. SQLite keeps the default suite isolated. To run these cases and a concurrent replay/dispatch race on SQL Server, set `HARVESTBRIDGE_TEST_SQLSERVER` locally to an encrypted connection to a dedicated test database. The test identity needs permission to create schemas and tables. Run the integration tests from the repository root.

```sh
dotnet test HarvestBridge.slnx --filter 'FullyQualifiedName~SalesWorkflowTests|FullyQualifiedName~SqlServerReplayTests'
```

Each workflow test creates a fresh `hbtest_<GUID>` schema for its Identity, Sales and fixture tables. Teardown removes that schema and its objects. After an interrupted test process, its generated schema may remain for inspection.

With the same workflow test connection, run the shared-stock contention case. It defaults to one trial of 50 simultaneous confirmations. Set `HARVESTBRIDGE_CONTENTION_TRIALS` to `100` for the pilot acceptance run. The test checks that each trial commits ten orders, rejects forty and accounts for all 1,000 kg.

```sh
HARVESTBRIDGE_CONTENTION_TRIALS=100 dotnet test HarvestBridge.slnx --filter FullyQualifiedName~SqlServerContentionTests
```

To verify the shipped EF migrations, create a separate empty database named `HarvestBridge_MigrationTest_<suffix>`. Set `HARVESTBRIDGE_MIGRATION_TEST_SQLSERVER` in the test process to a connection with database-owner permissions on that disposable database. This test applies the Identity migration, inserts a synthetic coordinator, applies the current migrations and checks the account and readiness endpoint. It leaves the resulting schema and synthetic row for inspection. Use a fresh test database for each run.

```sh
dotnet test HarvestBridge.slnx --filter FullyQualifiedName~SqlServerMigrationTests
```
