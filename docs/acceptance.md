# Acceptance and integration tests

Mahir runs the pooled-order demonstration against the integrated ASP.NET Core API and a real SQL Server writer. Each teammate supplies the fixtures and assertions for their own module. The values below are expected results for the implementation phase. All money is BDT. Business dates for storage use Asia/Dhaka, while event timestamps use UTC.

## Mahir’s backend verification · 5 December 2026

| Environment | Observed result |
| --- | --- |
| Local .NET 10 Release suite | 32 tests passed. The SQL Server concurrency test and the Postman collection require explicit configuration and were run separately. |
| Local API with Azure SQL Database | 13 workflow cases passed in isolated schemas. These covered the two Appendix A orders, quote revisions, stock and capacity failures, competing confirmations, cancellation, dispatch, resolutions and settlement handoff. Test adapters supplied Marketplace, Logistics and Settlement data. |
| Exported Postman collection against the local HTTPS fixture | Across the cancellation and resolution runs, all 102 HTTP requests completed and all 166 assertions passed. [Reproduction commands](postman/README.md#automated-evidence) |
| Azure development database after testing | The readiness endpoint returned HTTP 200. EF recorded the Identity and Sales migrations. The database had ten Sales tables, zero remaining test schemas and zero participant or order rows. |

The integrated Appendix A run, the full 36-case authorization matrix and the team load targets below remain open until the owner modules are available.

## Windows SQL Server verification · 13 December 2026

| Check | Observed result |
| --- | --- |
| Course database | SQL Server 2022 Developer Edition (64-bit), version `16.0.4255.1`, on Azure Windows Server. Both EF migrations applied and created 18 Identity and Sales tables. |
| Connection | The local API returned HTTP 200 for readiness using the VM's runtime login over SSH with strict SQL encryption. A different pinned certificate caused the readiness check to return HTTP 503. |
| Schema upgrade | A separate database started with the Identity migration. Upgrading to the current schema preserved the synthetic coordinator's password and role, and readiness changed from 503 to 200. |
| SQL Server confirmation | With module fixtures, one trial of 50 simultaneous confirmations passed after removing index gap locks from the per-key replay lookup. Ten orders committed and forty received a stock conflict. Four transient timeouts recovered on retry. Duplicate-key replay and the dispatch/cancel race also passed. |

The 100-trial pilot run and the tests against the integrated partner modules remain open. [Reproduce the SQL Server tests](postman/README.md#automated-evidence)

## Reproduce the Appendix A order

1. **Rafayet** publishes three lots of grade-A tomatoes at BDT 100/kg. Two buyers request 500 kg and 300 kg for the same destination and compatible delivery windows. A request may reference one or more listings. At this point all 900 kg and the full trip capacity remain available.
2. **Ahnaf** provides a trip with 1,000 gross kg and 50 crate positions. The shared fare is 4,000, compared with 4,000 for each separate trip. Only buyer B requests overnight pre-loading storage. Provide a compatible bay with at least 330 gross kg and 15 positions available for each booked day. The quoted storage fee is 300 for the stay.
3. **Mahir** creates a pooled plan with one quote for each buyer. Both accept the exact versions below. Confirm once as the assigned coordinator. The result contains two orders and five source lines. Farm 1 sells out. Farms 2 and 3 each have 50 kg left. The truck has 120 gross kg and ten positions free after allocating 800 net kg plus 80 kg of packaging in 40 crates.

| Source and selected terms | Listed kg | A booked kg | B booked kg | A freight | B freight |
| --- | ---: | ---: | ---: | ---: | ---: |
| Farm 1, cash on delivery | 400 | 200 | 200 | 1,000 | 1,000 |
| Farm 2, 30% produce advance | 300 | 150 | 100 | 750 | 500 |
| Farm 3, freight-only advance | 200 | 150 | 0 | 750 | 0 |
| **Total** | **900** | **500** | **300** | **2,500** | **1,500** |

**Packing and storage inputs.** Appendix A specifies gross weight, crates and storage charges by buyer. Use this line-level split to reproduce those totals. The fixture assumes 2 kg of packaging per crate and allocates B’s storage fee by net weight. Enter both B lines against the same overnight bay-day. A’s lines require no bay-days.

| Buyer / source | Net grams | Gross grams | Crates | Storage fee (BDT) |
| --- | ---: | ---: | ---: | ---: |
| A / Farm 1 | 200,000 | 220,000 | 10 | 0 |
| A / Farm 2 | 150,000 | 164,000 | 7 | 0 |
| A / Farm 3 | 150,000 | 166,000 | 8 | 0 |
| B / Farm 1 | 200,000 | 220,000 | 10 | 200 |
| B / Farm 2 | 100,000 | 110,000 | 5 | 100 |
| **Total** | **800,000** | **880,000** | **40** | **300** |

Freight is allocated by booked net weight at 4,000 ÷ 800 = 5 per kg. A saves 1,500 and B saves 2,500 compared with separate trips. At confirmation the per-line amounts due upfront are 0, 4,500 and 750 for A, and 0 and 3,000 for B. The coordinator records cash or transfer evidence through Chinmay’s payment workflow. Attempting collection with an unpaid required advance fails. After the advance is paid, Ahnaf’s operator can collect that line. Record storage intake and release only for B’s booked lines. Dispatch the pooled shipment.

**Receiving fixture.** Appendix A gives totals by buyer. The following attribution of A’s shortage and rejection to individual source lines is a test-data choice. Record it through the receiving workflow. A shortage is the difference between dispatched and delivered. A rejection is the difference between delivered and accepted.

| Buyer / source | Dispatched kg | Delivered kg | Accepted kg | Rejected kg | Short kg |
| --- | ---: | ---: | ---: | ---: | ---: |
| A / Farm 1 | 200 | 200 | 200 | 0 | 0 |
| A / Farm 2 | 150 | 140 | 130 | 10 | 10 |
| A / Farm 3 | 150 | 140 | 130 | 10 | 10 |
| B / Farm 1 | 200 | 200 | 200 | 0 | 0 |
| B / Farm 2 | 100 | 100 | 100 | 0 | 0 |
| **Total** | **800** | **780** | **760** | **20** | **20** |

**Chinmay** records buyer acceptance and discrepancies. A accepts 460 kg and B accepts 300 kg. Quoted freight remains fixed. Calculate each balance from accepted produce, quoted freight and storage, less payments already recorded.

| Buyer | Accepted produce | Freight | Storage | Paid in advance | Balance due |
| --- | ---: | ---: | ---: | ---: | ---: |
| A | 46,000 | 2,500 | 0 | 5,250 | **43,250** |
| B | 30,000 | 1,500 | 300 | 3,000 | **28,800** |

Export each buyer’s saved receipt in HTML and CSV. Compare line quantities, source, freight, advance, discrepancy and balance across both formats. Replaying the same payment reference must leave each balance intact. In a separate test, fully prepay a produce line, then accept sufficiently little that the final total falls below the amount paid. The settlement records the excess as credit or refund due. A repeated receipt submission must not create a second credit.

## Scenarios at module boundaries

Run each case from a fresh fixture. Capture the caller, input IDs or versions, response, and SQL Server state before and after the operation. Use synthetic accounts and GPS fixes in shared evidence.

| Case | Action and expected evidence | Owners |
| --- | --- | --- |
| Listing and request | The lot builder rejects invalid dates, empty stock, a negative price and produce advances outside `(0, 100]` percent. A farmer can revise or withdraw their unsold stock. A buyer can amend an open request. Already-confirmed order lines retain their original values. | Rafayet, Mahir |
| Quote revisions and assignment | Amend source, quantity, price, payment term or a charge after acceptance. Confirmation of the superseded version fails, including when the other buyer already accepted. Reaccept the revised version. A buyer or unassigned coordinator cannot confirm the plan. | Mahir |
| Partial capacity failure | Deplete the final lot, exceed only gross kg, exceed only crate positions, or exhaust just the second day of a two-day storage stay. Try each independently after both quote acceptances. Verify that order and reservation counts for both buyers, inventory, trip capacity and bay-day balances all match the pre-attempt snapshot. Correct the plan and obtain fresh acceptance for revised quotes. | Mahir, Rafayet, Ahnaf |
| Storage profile | Request a crop ineligible for the bay profile. Then present an intake checklist with a different profile ID or version. Each attempt fails at the corresponding eligibility or intake step. Check that custody has not advanced following a failed intake. | Ahnaf |
| Competing confirmations | Release 50 independent accepted plans together, each requiring 100 kg from the same 1,000 kg lot. Supply ample trip and storage capacity. In **each of 100 trials** exactly ten plans commit and the other 40 leave zero allocations. The ending lot balance is zero and total allocated weight is 1,000 kg. | Mahir, Rafayet, Ahnaf |
| Lost response or unavailable writer | Drop the response after commit, then retry the same confirmation with the original cooperative submission key. Return the same two order IDs and original reservations. Race two identical submissions and check the same result. Reusing the key with a different payload fails. While the writer is unreachable, confirmation, cancellation and dispatch cannot report success. Retry after recovery. | Mahir |
| Cancellation versus dispatch | Race authorized cancellation with dispatch on the same plan. If cancellation wins, release only unused commitments once and reject dispatch. Collected produce and occupied storage stay in custody pending physical release. If dispatch wins, keep allocations and record the coordinator’s resolution. Replay cancellation and physical release and compare balances. | Mahir, Ahnaf |
| Milestones and GPS | Track A and B through confirmation, collection, dispatch and receipt. Only B has an in-storage milestone. Each buyer sees only their order’s lines and milestones. A fix by the assigned driver changes the assigned coordinator’s map only. GPS cannot mark collection, delivery or settlement. | Ahnaf, Chinmay, Mahir |
| Tracking lifecycle | Start the assigned driver’s phone session on an active trip. With no fix show “Location unavailable.” Submit a fresh fix, its duplicate and an older fix arriving late. The latest capture time stays at the newest sample. After 60 seconds with no fresh fix mark it stale and show its age. Ending sharing, cancelling, or completing the trip closes the session. Further uploads to that session fail. A buyer and a coordinator assigned to another trip cannot read coordinates. | Ahnaf, Mahir |
| Receiving and disputes | Reject impossible quantities, duplicate receipt creation and payment reference reuse with mismatched details. Report a shortage and a rejection on separate fields. Open a dispute against the affected line and record a resolution. Re-export the saved receipt after a listing edit and confirm the original amount and quantities. | Chinmay, Rafayet |

### Authorization evidence

Mahir and Rafayet run all **36** cases from §3. Cross the following six protected actions with three caller identities and two access paths. Seed the legitimate owner and the unrelated participant so the latter has no permission over the target. For each action, exercise both its direct resource route and its linked-record lookup or command. Where both use a shared service, reach it with both identifiers and exercise the relationship check as well. An anonymous caller gets HTTP 401. An authenticated caller without permission gets HTTP 403. Run each unsafe request with the appropriate session/bootstrap antiforgery token so the tests exercise authorization. Verify no protected fields or state changes on every denial.

| Six actions | Three unauthorized identities | Two ways to reach the resource |
| --- | --- | --- |
| Edit lot, withdraw lot, view private request, amend private request, accept its quote, cancel request | Anonymous visitor, unrelated participant, operator without commercial permission | Direct resource ID, related record resolving to that resource |

Also run the six allowed owner actions as positive controls. Separately verify buyer confirmation denial, denials for GPS upload and reads outside active assignments, and a buyer milestone response free of coordinates and other buyers’ information.

## Measurable targets and handoff evidence

Use separate API and SQL Server hosts, each with **2 vCPUs and 4 GB RAM**, on one private network. Seed 10,000 lots, 5,000 buyer requests, 1,000 trip or storage bay-day records, and 1,000 saved receipts with five lines each. Warm up for one minute before each ten-minute load run. Add an identical stateless API instance for the two-instance export comparison. Record commit, seed version, instance count, achieved load, p95 and server-error rate so another teammate can reproduce the run.

| Measure | Pass condition | Evidence owner |
| --- | --- | --- |
| Catalogue search | 20 searches/s for ten minutes, 50 results per page, p95 ≤500 ms, server errors <1%. | Rafayet |
| Authorization | All 36 cases above denied without disclosure or mutation. | Mahir |
| Reservation reliability | Every one of the 100 contention trials meets the ten-success, forty-rollback invariant. Also retain a failed bay-day test with before/after balances. | Mahir and Ahnaf |
| Storage availability | Probe the storage list once per minute for two hours. At least 119 of 120 requests succeed within two seconds. Restart the API during the run with host, database and network healthy. Recovery takes ≤60 seconds. | Ahnaf |
| Tracking freshness | On a healthy network, at least 95% of new fixes are visible on the assigned coordinator’s map within five seconds of API **receipt**. Measure stale status separately using the original **capture** time. | Ahnaf |
| Receipt scale | Sustain 20 HTML exports/s on one API instance and ≥35/s on two, each with p95 ≤500 ms and server errors <1%, against the same database and receipts. | Chinmay |
| Receipt extensibility | Add the CSV product and creator with changes to at most one existing startup file. Run the receipt and dispute regressions and compare both exports of the same immutable receipt. | Chinmay |

## Integration readiness

1. Each owner maps their contracts and tables to at least one successful case and one rejected case above. Include reproducible fixture inputs, expected responses and expected balances in the implementation PR.
2. Mahir tests the assembled migrations against a clean SQL Server database, and tests upgrading from the last integrated revision once one exists. Run the whole Appendix A flow using real role-specific logins and the same API routes the portal calls.
3. Before the pilot demonstration, attach results for contention, an interrupted confirmation, a failed storage day, GPS privacy and both receipt balances. Mark each quality target measured, failed or unmeasured and include the environment. Mahir makes the final merge after resolving discrepancies.

## Case-study cross-reference

| Source | What the implementation must demonstrate |
| --- | --- |
| §§0–2, 4–5 | Six operating roles, versioned buyer acceptance, shared trip with buyer-specific storage, one authoritative writer, separate buyer and coordinator views. |
| §3 | Access matrix, search and export load, storage recovery, GPS freshness, contention and maintainability targets. |
| §§6, 9 | Separate publication, catalogue and credential services. Inject the allocation transaction. Exercise the harvest Builder, paired storage Abstract Factory products, and receipt Factory Method. |
| §7 | Stable allocation locking, complete rollback, idempotent retry, cancellation and loss of location connectivity. |
| §8 | Measure the one- and two-instance monolith before considering extraction. Receipt rendering is the first candidate and tracking is conditional on measured load. |
| Appendix A | Compare the five allocations, both kinds of advance, physical quantities and buyer balances with the worked example above. |
