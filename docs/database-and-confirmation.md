# SQL Server design and coordinator orders

Mahir owns `identity`, `sales`, the shared transaction runner and the migration history. SQL Server is the authority for inventory, capacity, commitments and money. The physical dictionary is split by table owner. Read the table definitions together when writing a migration.

| Schema | System of record | Physical dictionary |
| --- | --- | --- |
| `identity` | Cooperative, accounts, roles, claims, sign-in state | Identity tables below |
| `market` | Crop/grade, lots, request references, stock allocations | [Rafayet’s tables and constraints](marketplace.md) |
| `sales` | Plan, immutable quote versions and acceptances, confirmed orders and command history | Coordinator tables below |
| `logistics`, `tracking` | Providers, trips and fares, bays and days, reservations, custody, sessions and fixes | [Ahnaf’s tables and constraints](logistics.md) |
| `settlement` | Payment evidence, delivery, disputes, credits and saved receipt versions | [Chinmay’s tables and constraints](settlement.md) |

```mermaid
erDiagram
    USER ||--o{ LOT : publishes
    USER ||--o{ REQUEST : submits
    REQUEST ||--o{ REQUEST_LOT_REF : cites
    LOT ||--o{ REQUEST_LOT_REF : referenced
    TRIP ||--o{ PLAN : carries
    PLAN ||--o{ PLAN_REQUEST : groups
    REQUEST ||--o{ PLAN_REQUEST : enters
    PLAN_REQUEST ||--o{ QUOTE_VERSION : revises
    QUOTE_VERSION ||--|{ QUOTE_LINE : sources
    LOT ||--o{ QUOTE_LINE : prices
    QUOTE_VERSION ||--o| ACCEPTANCE : receives
    QUOTE_VERSION ||--o| BUYER_ORDER : binds
    BUYER_ORDER ||--|{ ORDER_LINE : contains
    ORDER_LINE ||--|| LOT_ALLOCATION : allocates
    ORDER_LINE ||--|| TRIP_RESERVATION : loads
    ORDER_LINE ||--o{ STORAGE_RESERVATION : books
    BAY_DAY ||--o{ STORAGE_RESERVATION : supplies
    BUYER_ORDER ||--o{ PAYMENT : credits
    BUYER_ORDER ||--o| RECEIPT : settles
    TRIP ||--o{ TRACKING_SESSION : authorizes
```

The diagram shows the confirmed path. A draft plan has zero orders and reservations. Each plan uses one trip. A trip can serve several independently confirmed plans. Each participating request is fully sourced into one order for one buyer. A quote line names exactly one farm lot. A line with overnight storage has a booking for each required local date.

## Physical conventions

* Use SQL Server `int` for Identity keys and `bigint IDENTITY` for business surrogate keys unless the table dictionary specifies a composite/shared key. `PK` means primary key, `FK` means foreign key, and `UQ` means unique constraint or index. All referenced IDs are FKs using the target’s type. All columns are required unless marked optional or managed as nullable by Identity.
* Quantities are integer grams (`bigint`), crate positions are `int`, BDT amounts/prices per kg are `decimal(19,2)`, and an advance percentage uses `decimal(5,2)`. Calculate using decimal arithmetic with sufficient intermediate precision. Round each produce/advance/storage line amount to the nearest poisha, midpoint away from zero. Reject values outside supported ranges before multiplying. Use fixed accepted amounts throughout settlement.
* Use UTC `datetime2(3)` for instants and SQL `date` for Asia/Dhaka bay days. Pickup and delivery windows have start < end. A booking covers [arrival date, departure date), including arrival and excluding departure. Bound descriptive text (`nvarchar`) and codes (`varchar`). Use named checks for permitted codes, nonnegative capacity/money and valid windows. Mutable aggregates include `rowversion` as an opaque edit token.
* Use one immutable seeded cooperative with `Id=1` in the pilot. Anchor users and aggregate roots to it. Validate every user, provider, lot, request and trip belongs to the same cooperative before linking. If multi-cooperative service is added, replace the singleton constraint and extend alternate keys and FKs to include cooperative scope before adding tenants.
* Keep `ON DELETE NO ACTION` on commercial, identity-to-business and cross-module links. Withdraw, disable, cancel, reverse or resolve rows with recorded actors and timestamps. Retain accepted versions, allocation history and ledger evidence. Add nonclustered indexes for child FK lookups used by joins and parent operations. SQL Server requires explicit definitions for those indexes.

## Identity tables

Map ASP.NET Core Identity’s standard `IdentityDbContext` entities into schema `identity`. Apply the stock concurrency stamps and indexes alongside these restrictions. Seed the cooperative before users and role assignments. Expose the minimum actor fields to other modules.

| Table | Keys and stored data | Enforcement and lookup |
| --- | --- | --- |
| `Cooperatives` | `Id int PK`, `Name nvarchar(120)`, `TimeZoneId varchar(64)`, `Currency char(3)` | Pilot check Id=1, Asia/Dhaka and BDT. |
| `Users` | `Id int PK`, `CooperativeId FK`, `DisplayName nvarchar(120)`, `IsActive bit` plus Identity username, email, normalized forms, password hash, security/concurrency stamps, lockout, confirmation and 2FA fields | Require normalized email at registration. UQ normalized email and username. Keep hashes, recovery data and stamps internal. |
| `Roles`, `UserRoles` | Roles have `Id int PK`, name, normalized name and stamp. UserRoles PK `(UserId,RoleId)`, both FKs. | Unique normalized role name. UQ UserId in UserRoles enforces one role per pilot user. |
| `UserClaims`, `RoleClaims` | Each has `Id int PK`, its owner FK and claim type/value | Index owner FK. Only the identity subsystem manages claims. |
| `UserLogins`, `UserTokens` | Identity PKs `(LoginProvider,ProviderKey)` and `(UserId,LoginProvider,Name)`. Both tables have a UserId FK. | Keep provider data within Identity. The pilot login flow uses email/password and cookie sessions. |

## Sales tables

Unqualified names in this section are in `sales`. Status/reason codes use bounded `varchar(32)`. Each actor field ending in `By` or `UserId` references `identity.Users.Id`. Business IDs refer to the indicated PK. `RequestRevision` and `OfferRevision` are positive integers. A new plan starts at round 0 and each quote issue assigns the next positive round number. These quote snapshots, including accepted terms, have insert-only content. Plan lifecycle lives in the mutable parent row.

| Table | Columns and references | Keys, checks and access path |
| --- | --- | --- |
| `Plans` | Id PK, CooperativeId, CoordinatorId → Users, TripId → logistics.Trips, Round, State, CreatedAtUtc, optional ConfirmedAtUtc/CancelledAtUtc, Version | State Draft / Quoted / Confirmed / CancelPending / Cancelled / Completed. Increment Round only when issuing a set of buyer versions. Index (CoordinatorId,State,Id) and (TripId,State,Id). FK assignment must match the trip. |
| `PlanRequests` | Id PK, PlanId → Plans, RequestId → market.Requests, IsActive bit | UQ (PlanId,RequestId), filtered UQ (RequestId) WHERE IsActive=1. A draft can release a member. Historical memberships stay queryable. UQ (PlanId,Id) for scoped joins. |
| `QuoteVersions` | Id PK, PlanRequestId → PlanRequests, Round, RequestRevision, TripId, FareOfferId → logistics.FareOffers, BuyerId, request destination and delivery-window snapshot, quoted trip destination and pickup/delivery window snapshots, IssuedBy, IssuedAtUtc | UQ (PlanRequestId,Round). Trip and offer must match plan and current round. Buyer must own the linked request. Every revision has its own Id. |
| `QuoteLines` | Id PK, QuoteVersionId → QuoteVersions, LotId → market.Lots, OfferRevision, FarmerId, farm label, crop/grade and collection point/window snapshots, NetG, GrossG, Crates, PricePerKgBdt, TermCode, optional ProduceAdvancePct, ProduceValueBdt, FreightShareBdt, StorageFeeBdt, AdvanceDueBdt | UQ (QuoteVersionId,LotId) and (QuoteVersionId,Id). NetG > 0, GrossG ≥ NetG, Crates > 0. Amounts ≥ 0. Terms checked as below. Index (LotId,QuoteVersionId). |
| `QuoteStorageDays` | Id PK, QuoteLineId → QuoteLines, BayDayId → logistics.BayDays, immutable profile identity/version, GrossG, Crates, FeeBdt | UQ (QuoteLineId,BayDayId). Positive quantities, fee ≥ 0. Rows exactly cover requested days. Store line fee as sum of its day fees. |
| `QuoteAcceptances` | QuoteVersionId PK/FK → QuoteVersions, AcceptedBy, AcceptedAtUtc | One durable consent per immutable version. Verify the request buyer, revision, active membership and current round under lock. |
| `Orders` | Id PK, PlanId, PlanRequestId, RequestId, QuoteVersionId, BuyerId, ConfirmedAtUtc | UQ RequestId, UQ QuoteVersionId, UQ (PlanId,Id), UQ (Id,QuoteVersionId). FKs to Plans, PlanRequests, Requests, Users and the accepted QuoteVersionId in QuoteAcceptances. Index (BuyerId,ConfirmedAtUtc,Id). |
| `OrderLines` | Id PK, OrderId, QuoteVersionId, QuoteLineId | UQ QuoteLineId and (OrderId,Id). Composite FKs (OrderId,QuoteVersionId) → Orders(Id,QuoteVersionId) and (QuoteVersionId,QuoteLineId) → QuoteLines(QuoteVersionId,Id). An order line retains every accepted source, quantity, term, charge, trip and storage day via immutable snapshots. |
| `CommandResults` | Id PK, CooperativeId, SubmissionKey uniqueidentifier, ActorId, Operation varchar(64), optional TargetId bigint, RequestHash binary(32), ResultJson nvarchar(max), CommittedAtUtc | UQ (CooperativeId,SubmissionKey). Result holds only stable authorized identifiers and the original outcome. The platform command store sets TargetId to NULL for a collection create and keys the scope by operation. Verify actor, operation, target and canonical hash on replay. All modules access this store through Mahir’s shared transaction runner. |
| `PlanEvents` | Id PK, PlanId, ActorId, Kind, AtUtc, optional Reason nvarchar(500) | Append with the transition. Index (PlanId,AtUtc,Id). Record cancellations, custody resolution and quote replacement reasons. |

Enforce the path from order to request with two composite FKs. Match `(PlanRequestId,PlanId,RequestId)` to one PlanRequests row and `(QuoteVersionId,PlanRequestId)` to one QuoteVersions row. Add the matching unique keys on those parents in the migration. Buyer and assignments are further checked in the same command transaction. Since RequestId is unique on Orders, a buyer who needs a replacement after a confirmed order is cancelled starts a new request. New and revised quotes before the first confirmation use the original open request.

## Pricing one round

1. Claim each open request through Marketplace and attach it to the draft. Record one trip with compatible route/destination and pickup/delivery windows. Match crop and grade and verify that each request’s lines sum to the requested net grams. Keep each buyer’s storage dates and facilities on that buyer’s lines. The coordinator enters the agreed storage fee by line and day. The API validates it and shows it to that buyer before consent.
2. Obtain the latest provider-approved `FareOfferId` for this plan and trip. Allocate its amount in **integer poisha** in proportion to each booked line’s net grams. Floor the exact shares, then award remaining poisha to the largest fractional remainders, breaking ties by ascending (RequestId, LotId). Buyer totals are the sums of their lines. Several plans may use a trip subject to its remaining capacity and approved fare budget. An additional fare portion never increases an earlier buyer’s accepted charges.
3. Compute produce value = net grams × price per kg / 1,000. For cash on delivery advance = 0. For a produce advance, percent must be > 0 and ≤ 100 and advance = rounded quoted produce value × percent / 100, rounded to poisha. Freight-only advance = exactly the line freight share. The percentage is NULL for the other two terms. Display due now, estimated delivery balance, each fee and the term before acceptance.
4. Issuing a round freezes versions for all buyers in that plan. A change to source, price, quantity, term, trip, freight, storage profile/dates/fees, request details or plan membership requires a new round and fresh buyer acceptance. Preserve earlier acceptances as evidence. Each quote records commercial revisions of its request and lots. An unrelated stock sale can leave a quote usable if enough stock remains and the terms still match.

## Atomic confirmation and retry

This is the only path that turns a draft into a sale. The coordinator submits the displayed round, plan ETag and one UUID idempotency key. The API authorizes the assigned coordinator on the plan before serving a result, including a replay.

1. Run one retryable unit with a fresh scoped context per attempt, one SQL connection and one explicit database transaction. Acquire an exclusive, transaction-owned `sp_getapplock` keyed by cooperative and submission UUID. Check its return code and set a bounded timeout. Read CommandResults. Identical completed command → return the same order IDs even if the original ETag is now old. A different actor, operation, target or body cannot reuse the result. Validate the ETag on first execution.
2. Lock the plan, current memberships, requests, quote versions and acceptances. Next lock lots, trip and approved fare, and every required bay-day. Acquire each class in that order and rows in ascending PK order by explicit keyed lock acquisition, using `UPDLOCK, HOLDLOCK` or equivalent atomic guarded operations. Precreate capacity rows. A missing day is a conflict. Require matching assignments, current commercial revisions and all buyer acceptances inside the transaction. Compare the pinned fare offer with the latest revision under the same plan/trip locks the operator uses to issue a replacement. Every competing writer, including capacity edits, follows the relevant part of the same order.
3. Aggregate by resource before comparing. Check remaining marketable net grams per lot, gross grams and crates on the trip, the remaining fare budget, and gross grams and crate positions on **each** bay-day. Validate route, windows, active states, provider and storage profile version. A stale commercial quote or an insufficient resource aborts the whole plan. Return a typed 409 so the coordinator can re-source or requote.
4. Insert one Orders row per request and one OrderLines row per accepted source. Pass line IDs to the Marketplace and Logistics ports on the same transaction. Decrement available stock, create allocations, mark sold-out lots, consume fare/vehicle space and reserve all applicable bay-days. Use guarded updates with affected-row checks, nonnegative balances and unique per-line reservations. Set request state to fulfilled, mark plan confirmed, append milestones and PlanEvents, and insert CommandResults with the exact IDs. Commit once.
5. A timeout/deadlock rolls back the entire attempt. On a transient error, use a bounded retry of the whole transaction with the original key. If the connection drops at commit, reconnect to the writer and look up that key before trying again. If the writer is unreachable, return 503 and retain the client draft and key for retry. Never signal success from local state. Keep network calls, rendering and GPS outside this transaction. [EF Core transactions](https://learn.microsoft.com/en-us/ef/core/saving/transactions) · [Transaction-owned application locks](https://learn.microsoft.com/en-us/sql/relational-databases/system-stored-procedures/sp-getapplock-transact-sql?view=sql-server-ver17)

## Cancellation, dispatch and finality

* An assigned coordinator can abandon a draft and deactivate its plan memberships. A buyer may cancel an open request. The request revision/state prevents its old quote from being confirmed, and the coordinator rebuilds the pool.
* For a confirmed plan, cancellation and collection/dispatch acquire the same plan lock first. A trip-wide transition spanning plans locks participating plans in ascending ID, stabilizes membership under the trip lock and retries the whole operation if the participating set changed. A concurrent confirmation rechecks trip state under the trip lock.
* Before dispatch, release each unused lot allocation, truck reservation and bay-day reservation once. For stock already collected or occupying a bay, record `CancelPending` with custody outstanding, release only unused reservations and wait for the operator’s physical return/release evidence. Finalize the cancellation and refundable payments under the same plan lock once custody is resolved. Track releases cumulatively so a retry cannot restore the same units twice.
* After dispatch, reject automatic cancellation and record the coordinator’s resolution against the shipment or a delivery dispute. Preserve physical milestones, fixed charges and audit history. After the last order’s receipt and custody disposition, the transaction handling the final milestone asks Sales to mark the plan Completed. If a recorded issue remains open, the coordinator’s resolution handler performs the same completion check. Financial collections may continue against a completed order. Trip closure also closes tracking.
* User edits use `rowversion` and `If-Match`. SQL locks and conditional counters enforce cross-row capacity. A stale screen returns 412 and the current authorized view can be reloaded. [EF Core concurrency tokens](https://learn.microsoft.com/en-us/ef/core/saving/concurrency)

Mahir’s integration PR must demonstrate the Appendix A allocation, failure on the last bay-day, lost confirmation response, safe retry and a dispatch/cancel race on real SQL Server. [Acceptance evidence](acceptance.md)
