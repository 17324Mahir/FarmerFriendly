# Receiving and settlement | Chinmay

A buyer may receive less produce than the truck dispatched, or reject some delivered produce. Record those quantities separately for each source line. Price the accepted grams at the confirmed price. Keep the agreed freight and storage charges, and credit the payments actually recorded. Chinmay owns these rules, the buyer's receiving screen, the coordinator's payment/dispute screens, and HTML and CSV receipt exports.

## Start here

Settlement is already part of the shared ASP.NET Core API on `Mahir`. The merged work includes Chinmay's receipt calculations and exports, and the `Settlement` migration created all five tables on the shared SQL Server. Work from `origin/Mahir` and make changes in the existing module. [Merged Settlement PR](https://github.com/17324Mahir/FarmerFriendly/pull/1)

| If you need to change | Start in |
| --- | --- |
| Payment validation, receiving or disputes | [SettlementController.cs](../Presentation/Api/Controllers/SettlementController.cs) and the handlers it calls |
| Receipt math or document layout | [ReceiptPricing.cs](../BusinessLogic/Services/Settlement/ReceiptPricing.cs) and [Exports](../BusinessLogic/Services/Settlement/Exports) |
| Current balance, cancellation credit or pickup clearance | [SettlementLedger.cs](../BusinessLogic/Services/Settlement/SettlementLedger.cs) |
| Buyer and coordinator forms | [Settlement.tsx](../Presentation/Portal/src/features/settlement/Settlement.tsx) |
| Persistence or integration tests | [SettlementModel.cs](../DataAccess/EF/SettlementModel.cs) and [SettlementWorkflowTests.cs](../tests/HarvestBridge.IntegrationTests/Sales/SettlementWorkflowTests.cs) |

1. Run the [settlement fixture tests](#test-the-integration) before changing a handler. They exercise the real login, Sales and Settlement modules with synthetic Marketplace records and test-only Logistics adapters.
2. Work with Ahnaf on the [shipment evidence handoff](#transactions-and-integration). For a confirmed order, live receiving needs Logistics to provide each line's actual dispatch weight and record `Received`. The shared API and tables are ready for that connection.
3. Re-run the same workflow with both real modules when they are connected. Follow the [team pull request process](team-workflow.md#open-your-pull-request) and include your test results and the change in order state or balance.

## Money and quantity rules

For each confirmed line, read the immutable order snapshot from Mahir. Calculate the quoted produce value from booked grams × price per kg ÷ 1,000. Use decimal arithmetic and round to the nearest BDT 0.01 per line, with midpoint values rounded away from zero. Sum the rounded line amounts. Use the quote's stored freight and storage shares, including its rounding adjustments.

| Listing term | Required before collection of that line |
| --- | --- |
| `CashOnDelivery` | BDT 0.00. |
| `ProduceAdvance` | The confirmed produce-advance amount, calculated from the quoted line produce value × the farmer's percentage ÷ 100, rounded to BDT 0.01. |
| `FreightOnlyAdvance` | The line's confirmed freight share. |

For each line, require `0 ≤ acceptedG ≤ deliveredG ≤ dispatchedG`. Derive `rejectedG = deliveredG − acceptedG` and `shortG = dispatchedG − deliveredG`. Require an explanation when either is positive. All lines of the buyer's order must appear exactly once, including a completely missing line with zero delivered. One final receiving submission closes the order's receiving step. This pilot choice still permits partial delivery, rejection and a credit larger than the amount due.

At issue, compute the invoice as the sum of rounded accepted produce value, fixed freight and agreed storage. Subtract net recorded cash/transfers through the receipt transaction. Store `DueAtIssue = max(invoice − netPaid, 0)` and `CreditAtIssue = max(netPaid − invoice, 0)`. Later deposits and actual refunds change the **current balance**. Both export formats keep the figures recorded at issue. A recorded credit represents money owed to the buyer. Only a recorded outbound refund constitutes repayment.

## SQL Server tables

All tables are under `settlement`. Domain IDs/gram counts are `bigint`, identity user/cooperative IDs are `int`, money is `decimal(19,2)` BDT, instants are `datetime2(3)` UTC. Fields are required unless marked optional. Keep immutable facts using `NO ACTION` relationships. Resolve cooperative and buyer ownership through the linked sales order. Sales supplies `UNIQUE(OrderId,Id)` on order lines for composite references.

| Table and key | Columns and relationships | Constraints, indexes and purpose |
| --- | --- | --- |
| `Payments` (`Id` PK) | `CooperativeId → identity.Cooperatives`, `OrderId → sales.Orders`, optional `OrderLineId`, `Kind varchar(24)`, `Method varchar(12)`, `Amount`, `Reference nvarchar(100)`, `RecordedBy → identity.Users`, `OccurredAtUtc,RecordedAtUtc`. Optional line uses FK `(OrderId,OrderLineId) → sales.OrderLines(OrderId,Id)`. | Amount > 0. Kind `Advance` requires a line. Kinds `Delivery` and `Refund` require a null line. Method `Cash` or `Transfer`. Unique `(CooperativeId,Reference)` across incoming and outgoing evidence. Canonicalize/trim references consistently at entry. Index `(OrderId,Kind,OrderLineId)` including amount. |
| `Receipts` (`Id` PK) | `OrderId → sales.Orders`, `IssuedBy → identity.Users`, `IssuedAtUtc`, `ProduceTotal,FreightTotal,StorageTotal,InvoiceTotal,NetPaidAtIssue,DueAtIssue,CreditAtIssue`. | Unique `OrderId` and unique `(OrderId,Id)`. Nonnegative amounts. Check invoice = produce + freight + storage and due − credit = invoice − net paid. At least one of due/credit is zero. Frozen header supports repeatable exports. |
| `ReceiptLines` (PK `ReceiptId,OrderLineId`) | `OrderId`, composite parent FKs `(OrderId,ReceiptId) → Receipts(OrderId,Id)`, `(OrderId,OrderLineId) → sales.OrderLines(OrderId,Id)`. Store `FarmLabel nvarchar(160)`, `DispatchedG,DeliveredG,AcceptedG`, optional `DiscrepancyNote nvarchar(500)`, `PricePerKg,AcceptedValue,FreightShare,StorageShare,AdvancePaidAtIssue`. | Unique `OrderLineId`, order of quantities as above, nonnegative amounts. Rejected and short grams are differences. Copy the farmer label and monetary facts at issue. Reconcile header totals with lines in the issuing transaction. |
| `Disputes` (`Id` PK) | `ReceiptId,OrderLineId → ReceiptLines` by composite FK, `OpenedBy → identity.Users`, `OpenedAtUtc`, `Reason nvarchar(500)`, `Status varchar(12)`, optional `Resolution nvarchar(500),ResolvedBy → identity.Users,ResolvedAtUtc`, `Version rowversion`. | Status `Open` or `Resolved`. Require nonblank reason. Require all three resolution fields on resolution, all null while open. Filtered unique `(ReceiptId,OrderLineId)` where Open prevents competing open cases. Index `(Status,OpenedAtUtc,Id)`. |
| `Cancellations` (PK `OrderId → sales.Orders`) | `RecordedAtUtc`, `RecordedBy → identity.Users`, `RefundableAtCancellation`, `Reason nvarchar(500)`. | Credit >= 0. Exactly one financial closeout per final pre-dispatch cancellation. Prevent an ordinary receipt on the same order under the order lock. |

The sales snapshot remains the source for farmer/listing identifiers, grade, booked quantity, accepted percentage, and expected advance. Link it through the validated order-line FK. Use the persisted `FarmLabel` in receipt exports so a later account rename cannot change the document.

## HTTP contracts

Every path starts with `/api/v1`. Apply the authenticated buyer's order ownership or the coordinator's active assignment on every read, export and write. A linked line or dispute must belong to the specified order. Authorization follows the recorded coordinator assignment even after trip completion or cancellation, so the assigned coordinator can settle a balance or refund a credit. Use the server as the source of recorded timestamps. Exchange the occurrence time in UTC with a trailing Z and reject future payment evidence. An advance must have occurred on or after confirmation. Use strings for `bigint` IDs, gram counts and decimal BDT fields. Reuse the host's command-key, validation error and ETag conventions.

| Method and path | Actor and request | Success and retries |
| --- | --- | --- |
| `POST /orders/{orderId}/payments` | Assigned Coordinator supplies `kind,method,reference,amount,occurredAtUtc` and `orderLineId` for an advance. Require a traceable cash voucher or transfer reference. | 201 with evidence ID and balance. Identical reference and business payload return the original payment after authorization. Conflicting reuse returns 409. |
| `GET /orders/{orderId}/settlement` | Owning Buyer or assigned Coordinator. | Show line advance obligations, recorded amounts, receipt ID if issued, remaining due or refundable credit. The payment evidence array is visible only to the assigned coordinator. |
| `POST /orders/{orderId}/receipts` | Owning Buyer sends every dispatched source line with `orderLineId,deliveredG,acceptedG` and optional `discrepancyNote`. Derive buyer, dispatched grams and all money server-side. | 201, receipt ID and due/credit at issue. Identical keyed replay returns the committed receipt. A different second receiving payload returns 409. |
| `GET /orders/{orderId}/receipts/{receiptId}` | Owning Buyer or assigned Coordinator. | Saved receipt read model. |
| `GET /orders/{orderId}/receipts/{receiptId}/exports/{format}` | Same policy as receipt read, with `html` or `csv`. | 200, UTF-8 HTML or downloadable CSV from the same saved receipt. Escape HTML and CSV fields, including spreadsheet-formula prefixes in free text. |
| `POST /orders/{orderId}/disputes` | Owning Buyer supplies `receiptId,orderLineId,reason`. | 201, Open dispute with ETag. |
| `GET /orders/{orderId}/disputes`, `POST /orders/{orderId}/disputes/{disputeId}/resolve` | Owner buyer or assigned coordinator may read their order's disputes. Assigned Coordinator may resolve with a nonblank decision and `If-Match`. | Resolution returns the decision and new ETag. A stale edit returns 412. Preserve the receipt and the evidence ledger. Record any actual refund through the payments route. |

Anonymous protected calls return 401. Forbidden role/ownership returns 403. Return 409 for an invalid transition, unpaid advance during collection, a duplicate with different facts, or a refund exceeding the current credit. For example, submit a cash `Advance` of `"4500.00"` for A's Farm 2 order line, then submit A's `"750.00"` freight advance on Farm 3 under a different reference. Each obligation uses only its own line's evidence.

An example response from `GET /api/v1/orders/101/settlement` for the owning buyer after dispatch and before receipt issuance is below. Substitute IDs from the confirmed order when testing.

```json
{
  "orderId": "101",
  "receiptId": null,
  "receiptIssued": false,
  "advancesPaidBdt": "4500.00",
  "balanceDueBdt": null,
  "refundableCreditBdt": "0.00",
  "lines": [
    {
      "orderLineId": "501",
      "dispatchedG": "150000",
      "advanceDueBdt": "4500.00",
      "advancePaidBdt": "4500.00"
    }
  ],
  "payments": null
}
```

Before receipt issuance, the portal uses `lines[].dispatchedG` to open the receiving form once every line has a recorded dispatch weight. A null weight at this stage means dispatch evidence is unavailable for that line. A null `balanceDueBdt` means the invoice is pending. After issuance, use `receiptId` to read the saved amounts and fetch an export. Those amounts stay fixed while the settlement summary reflects new payments or refunds.

## Transactions and integration

| Boundary | Behavior |
| --- | --- |
| Sales → Settlement | [SettlementOrderFacts](../BusinessLogic/Services/Sales/Contracts/SettlementOrderFacts.cs) supplies the owner, assigned coordinator and frozen line facts, including booked net grams, price, required advance and charges. Settlement reads this snapshot after confirmation. |
| Logistics → `IAdvanceGate.EnsureCollectableAsync(scope, orderLineId, ct)` | Call after taking the plan lock and before writing collection. The gate checks the confirmed state and advances for that exact line, including a zero requirement for cash on delivery. Gate and collection share the transaction. |
| Settlement → `ISettlementShipmentEvidence.GetDispatchFactsAsync(scope, orderId, ct)` | Return one `DispatchedLine` per dispatched source on the order. Each carries a Sales `OrderLineId` and verified `DispatchedG` greater than zero and at most the booked grams. The receipt endpoint waits until the entire order has evidence. |
| Settlement → `ISettlementShipmentEvidence.AppendReceivedAsync(scope, orderId, lineIds, ct)` | Record the `Received` milestones using the supplied context and transaction. Leave the commit to the command runner. A failure rolls back the receipt and milestones together. A replay after commit returns the same receipt. |
| Sales → `ISettlementOrders.RecordCancellationAsync(scope, orderId, actor, reason, ct)` | On final pre-dispatch cancellation, record the refundable cash already paid. Close collection and incoming payments for the cancelled order. Actual refunds may draw down the available credit. A dispatch-wins or custody dispute follows the coordinator's resolution workflow. |

See the [current Settlement interfaces](../BusinessLogic/Services/Settlement/SettlementContracts.cs) and the [test adapter](../tests/HarvestBridge.IntegrationTests/Sales/FixtureSettlementEvidence.cs). Ahnaf registers the real `ISettlementShipmentEvidence` as a scoped service and makes `Received` visible through `ILogisticsOrderAllocation.ShipmentProgressAsync`. Chinmay can then verify that the portal refreshes the order timeline and that the final receipt can complete the plan once other custody and dispute conditions are satisfied.

For payment, receipt, cancellation or refund, take the plan lock first, then affected order rows in ascending order as needed. Reuse the host's transaction. The [payment handler](../BusinessLogic/Services/Settlement/SettlementPayments.cs) takes a transaction-owned SQL Server lock for the normalized reference and compares the original order, line, kind, method, amount and occurrence time after authorization. Each advance voucher covers one confirmed line. Record a distinct reference for each installment. Cap advances at the confirmed obligation and require available credit for a refund. Partial acceptance or an excess delivery payment can still create a credit.

Enforce these payment transitions under the same plan and order locks.

| Current order or line condition | Permitted new entry |
| --- | --- |
| Confirmed and the line awaits collection | Advance up to the unpaid requirement on that exact line. COD has zero required advance. |
| Line collected or dispatched, receipt pending | Close advances for the collected line. Other lines awaiting collection can still receive their own advances. The buyer can issue the receipt after every active line has dispatched. Record delivery payments after the receipt establishes the invoice. |
| Receipt issued, including after trip completion | Record an actual delivery payment, or a refund up to the live overpayment. An additional receipt or advance fails with 409. |
| Cancellation pending physical return | Block new payments, refunds, collection and receiving until the plan has a final custody disposition. Preserve previously recorded evidence. |
| Final pre-dispatch cancellation | Refund up to the remaining credit, with original payments and cancellation closeout retained. |

If a receipt priced at BDT 100.00 has BDT 120.00 already paid, store BDT 20.00 credit at issue. Two distinct BDT 15.00 refund requests can produce one successful refund. The other sees only BDT 5.00 credit and returns 409. Replaying the successful refund reference then leaves BDT 5.00 credit. Use the same test for a cancelled order with an advance of BDT 20.00.

Use the receipt's invoice (zero for final cancellation) to calculate live net balance as invoice − total incoming Advances and Delivery payments + total actual Refunds. If the result is negative, expose its absolute value as refundable credit. Before receipt or cancellation, report the amount of confirmed advances paid and outstanding by line. Payment evidence is append-only. A dispute resolution records the finding and links the reader to the receipt and current balance. Record a refund only once the coordinator has evidence that money moved.

## Test the integration

Run the receipt, payment, dispute and cancellation tests from the repository root. The default SQLite cases require no SQL Server login.

```sh
dotnet test HarvestBridge.slnx --configuration Release --filter FullyQualifiedName~SettlementWorkflowTests
```

For SQL Server verification, set `HARVESTBRIDGE_TEST_SQLSERVER` locally to a connection to the separate workflow test database, then run the same command. The test runner creates isolated schemas and removes them afterward. See the [SQL Server test setup](postman/README.md#automated-evidence). Coordinate any future model changes with Mahir through the [shared migration process](windows-sql-server.md#apply-migrations).

## Evidence for your next PR

- The fixture verifies BDT 43,250 and BDT 28,800 due at issue, unchanged export bytes after a later payment, denial of another buyer's order, and rollback and retry if recording a milestone fails.
- When the real Logistics adapter is available, repeat those checks with recorded dispatch and Received milestones. Include the HTTP status and resulting balance or plan state. Show both buyers' receipt totals and verify that a later payment changes the live balance while both exports retain the original figures.
- Use the [acceptance cases](acceptance.md) for refund races, zero delivery, privacy checks and the export load target. Report which tests used the real adapters and which used fixtures.
