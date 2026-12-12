# Receiving and settlement | Chinmay

A buyer may receive less produce than the truck dispatched, or reject some delivered produce. Record those quantities separately for each source line. Price the accepted grams at the confirmed price. Keep the agreed freight and storage charges, and credit the payments actually recorded. Chinmay owns these rules, the buyer's receiving screen, the coordinator's payment/dispute screens, and HTML and CSV receipt exports.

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
| `GET /orders/{orderId}/settlement` | Owning Buyer or assigned Coordinator. | Show line advance obligations, recorded amounts, receipt if issued, remaining due or refundable credit. The buyer projection omits internal evidence and operator notes. |
| `POST /orders/{orderId}/receipts` | Owning Buyer sends every dispatched source line with `orderLineId,deliveredG,acceptedG` and optional `discrepancyNote`. Derive buyer, dispatched grams and all money server-side. | 201, receipt ID and due/credit at issue. Identical keyed replay returns the committed receipt. A different second receiving payload returns 409. |
| `GET /orders/{orderId}/receipts/{receiptId}` | Owning Buyer or assigned Coordinator. | Saved receipt read model. |
| `GET /orders/{orderId}/receipts/{receiptId}/exports/{format}` | Same policy as receipt read, with `html` or `csv`. | 200, UTF-8 HTML or downloadable CSV from the same saved receipt. Escape HTML and CSV fields, including spreadsheet-formula prefixes in free text. |
| `POST /orders/{orderId}/disputes` | Owning Buyer supplies `receiptId,orderLineId,reason`. | 201, Open dispute with ETag. |
| `GET /orders/{orderId}/disputes`, `POST /orders/{orderId}/disputes/{disputeId}/resolve` | Owner buyer or assigned coordinator may read their order's disputes. Assigned Coordinator may resolve with a nonblank decision and `If-Match`. | Resolution returns the decision and new ETag. A stale edit returns 412. Preserve the receipt and the evidence ledger. Record any actual refund through the payments route. |

Anonymous protected calls return 401. Forbidden role/ownership returns 403. Return 409 for an invalid transition, unpaid advance during collection, a duplicate with different facts, or a refund exceeding the current credit. For example, submit a cash `Advance` of `"4500.00"` for A's Farm 2 order line, then submit A's `"750.00"` freight advance on Farm 3 under a different reference. Each obligation uses only its own line's evidence.

## Transactions and integration

| Boundary | Behavior |
| --- | --- |
| Mahir → Settlement | Given the confirmed order/line and plan, Sales supplies order owner, assigned coordinator, source, booked net grams, payment term and required advance, frozen price and per-line shares. Request status/quote data cannot authorize money movement before commitment. |
| Ahnaf → `IAdvanceGate.EnsureCollectable(orderLineId,tx)` | Under the shared plan lock, check active confirmed state. Sum recorded Advances for **this line**. Permit collection if the amount covers its stored advance obligation, including zero for COD. Gate and physical collection commit together. |
| Chinmay → `IShipmentMilestones.GetDispatchFacts(orderId,tx)` | Return the actual dispatched line IDs and net grams for this buyer. Require dispatch of each active line before accepting the final receipt. Verify the input line set matches exactly. |
| Chinmay → `IShipmentMilestones.AppendReceived(orderId,lineIds,tx)` | Insert immutable receipt header and lines and append Received milestones in one transaction. Any failed milestone insert rolls back the receipt. Allow replay to return the same receipt after commit. |
| Mahir → `RecordCancellation(orderId,tx)` | At final pre-dispatch cancellation, lock the order and insert the cancellation record with the refundable net amount paid. The pilot waives undelivered charges on that final cancellation. Close collection/payment intake for the cancelled order, allow actual refunds against available credit, and return the existing record on replay. A dispatch-wins or custody dispute goes to the coordinator's resolution workflow. |

For payment, receipt, cancellation or refund, acquire the plan lock, then affected order rows in ascending order and reuse the host's transaction. Serialize payment and receipt so the snapshot includes exactly the evidence committed at that point. Check idempotency before applying mutable state tests after authorization. For an insert race on a normalized reference, retry the lookup in a clean transaction and compare order, line, kind, method, amount and occurrence time. A payment on another person's order must never leak through replay. Each advance voucher in the pilot covers one confirmed line. For installments, record a distinct piece of evidence for each payment. Cap incoming line advances at their confirmed obligation, accept delivery payments after receipt, and require positive available credit for a refund. An overpayment can still arise from partial acceptance or an excess delivery payment.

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

The API uses the shared login, `HarvestBridgeDbContext` and Sales plan transaction. The `Settlement` migration adds five tables under the `settlement` schema. Apply it through the [shared SQL Server migration process](windows-sql-server.md#apply-migrations) after the integration is merged.

Run the receipt, payment, dispute and cancellation tests from the repository root.

```sh
dotnet test HarvestBridge.slnx --filter FullyQualifiedName~SettlementWorkflowTests
```

The fixture confirms Sales orders and supplies dispatch and receiving evidence through the Logistics port. To run the SQL Server cases, set `HARVESTBRIDGE_TEST_SQLSERVER` to a connection to the separate workflow test database. See [SQL Server test setup](postman/README.md#automated-evidence). Live Logistics must register `ISettlementShipmentEvidence` before buyers can issue receipts.

## Implementation sequence and evidence

1. Agree on sales snapshots, both logistics ports and a minimal five-line Appendix A fixture. Build line arithmetic and discrepancy tests, including free produce, a 100% advance, zero delivered, short weight versus rejected weight and an overpayment.
2. Write SQL mappings and transaction handlers, then the buyer receiving screen and coordinator evidence/dispute screens. Test payment replay with a changed amount, duplicate receipt, collection with a partly paid advance, two simultaneous refunds, cancellation with prior advances and a payment racing receipt issue.
3. Implement an `AcceptanceExportCreator` with a factory method for the HTML document. Add a CSV document and creator through registration. Both consume one authorized, immutable receipt projection. Add no branching on output format to calculating or settling the invoice.
4. Demonstrate buyer A owes BDT 43,250 and B owes BDT 28,800 at receipt in Appendix A. After recording final payment, verify that live due changes to zero and both exported receipts still match their original figures. Include per-order privacy tests, the HTML export load results, and the CSV extension regression evidence in the PR. [Acceptance cases](acceptance.md)
