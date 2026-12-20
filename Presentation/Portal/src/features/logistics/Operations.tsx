import { useState } from "react";
import { Plus } from "lucide-react";
import { Action, Amount, Field, Id, Ledger, List, Panel, Reload, Weight } from "../shared/Controls";
import {
    dateTime,
    decimal,
    grams,
    kg,
    local,
    money,
    params,
    range,
    required,
    text,
    useList,
    utc,
    version,
    words,
} from "../shared/data";
import { Status } from "../workspace/Records";
import { Position } from "./Tracking";

type Trip = {
    tripId: string;
    vehicleId: string;
    destination: string;
    pickupFromUtc: string;
    pickupToUtc: string;
    deliverFromUtc: string;
    deliverToUtc: string;
    driverId?: number;
    maxGrossG: string;
    maxCrates: number;
    fareBudgetBdt: string;
    freeGrossG: string;
    freeCrates: number;
    status: string;
    etag?: string;
    planIds?: string[];
};
type Fare = { planId: string; revision?: number; amountBdt?: string; fareOfferId?: string };
type Line = {
    orderLineId: string;
    pickupPoint: string;
    netG: string;
    grossG: string;
    crates: number;
    state: string;
    canReturn?: boolean;
    profileId: string;
    profileCode: string;
    checklist?: string[];
    storageFrom?: string;
    storageUntil?: string;
};
type Day = {
    localDate: string;
    bayDayId: string;
    maxGrossG: string;
    maxCrates: number;
    freeGrossG: string;
    freeCrates: number;
    profileId: string;
    profileCode?: string;
    etag?: string;
};
type Bay = { bayId: string; code: string; location: string; days: Day[] };
function Limits({ item }: { item?: Day | Trip }) {
    return (
        <>
            <Weight
                label="Gross capacity"
                name="weight"
                defaultValue={item?.maxGrossG ? kg(item.maxGrossG) : ""}
            />
            <Field
                label="Crate positions"
                name="crates"
                type="number"
                min={1}
                max={2147483647}
                defaultValue={item?.maxCrates}
            />
        </>
    );
}
const limits = (f: FormData) => ({
    maxGrossG: grams(text(f, "weight")),
    maxCrates: Number(text(f, "crates")),
});

function TripForm({ trip: t, done }: { trip?: Trip; done: () => void }) {
    return (
        <Action
            label={t ? "Save trip" : "Publish trip"}
            run={(f) => {
                const pickupFromUtc = utc(text(f, "pStart")),
                    pickupToUtc = utc(text(f, "pEnd")),
                    deliverFromUtc = utc(text(f, "dStart")),
                    deliverToUtc = utc(text(f, "dEnd"));
                range(pickupFromUtc, pickupToUtc);
                range(deliverFromUtc, deliverToUtc);
                range(pickupFromUtc, deliverToUtc);
                return {
                    path: t ? "/trips/" + t.tripId : "/trips",
                    method: t ? "PATCH" : "POST",
                    etag: t ? version(t.etag) : undefined,
                    body: {
                        vehicleId: required(f, "vehicle"),
                        destination: required(f, "destination"),
                        driverId: Number(text(f, "driver")) || null,
                        pickupFromUtc,
                        pickupToUtc,
                        deliverFromUtc,
                        deliverToUtc,
                        ...limits(f),
                        fareBudgetBdt: decimal(text(f, "fare")),
                    },
                };
            }}
            done={done}
        >
            <p className="muted">Use Dhaka time for both windows.</p>
            <div className="form-grid">
                <Id name="vehicle" label="Vehicle ID" defaultValue={t?.vehicleId} />
                <Field
                    name="driver"
                    label="Driver ID (optional)"
                    defaultValue={t?.driverId}
                    type="number"
                    min={1}
                    max={2147483647}
                    required={false}
                />
                <Field label="Destination" name="destination" maxLength={240} defaultValue={t?.destination} />
                <Amount label="Fare budget" name="fare" defaultValue={t?.fareBudgetBdt} />
                <Field
                    type="datetime-local"
                    name="pStart"
                    label="Pickup from"
                    defaultValue={local(t?.pickupFromUtc)}
                />
                <Field
                    type="datetime-local"
                    name="pEnd"
                    label="Pickup until"
                    defaultValue={local(t?.pickupToUtc)}
                />
                <Field
                    type="datetime-local"
                    name="dStart"
                    label="Delivery from"
                    defaultValue={local(t?.deliverFromUtc)}
                />
                <Field
                    type="datetime-local"
                    name="dEnd"
                    label="Delivery until"
                    defaultValue={local(t?.deliverToUtc)}
                />
                <Limits item={t} />
            </div>
        </Action>
    );
}
function Fares({ tripId }: { tripId: string }) {
    const fares = useList<Fare>("/trips/" + tripId + "/fare-requests");
    const [note, setNote] = useState("");
    return (
        <div className="stack">
            <h3>Fare approvals</h3>
            {note && (
                <p role="status" className="notice">
                    {note}
                </p>
            )}
            <List resource={fares} empty="No plans are waiting for a fare.">
                {(rows) =>
                    rows.map((r) => (
                        <details key={r.planId}>
                            <summary>
                                Plan #{r.planId} /{" "}
                                {r.fareOfferId
                                    ? "Offer #" + r.fareOfferId + " for " + money(r.amountBdt!)
                                    : "Awaiting fare"}
                            </summary>
                            <Action<{ fareOfferId: string }>
                                label="Approve fare"
                                confirm={r.revision ? "A revised fare requires a new quote round. Continue?" : undefined}
                                run={(f) => ({
                                    path: "/trips/" + tripId + "/fare-offers",
                                    body: {
                                        planId: r.planId,
                                        expectedRevision: r.revision ?? 0,
                                        amountBdt: decimal(text(f, "fare")),
                                    },
                                })}
                                done={(r) => {
                                    setNote("Fare offer #" + r.fareOfferId + " approved.");
                                    void fares.load();
                                }}
                            >
                                <Amount name="fare" label="Share of trip fare" />
                            </Action>
                        </details>
                    ))
                }
            </List>
        </div>
    );
}
function Handling({ storage, id }: { storage?: boolean; id: string }) {
    const list = useList<Line>(storage ? "/storage-bays/" + id + "/arrivals" : "/trips/" + id + "/manifest");
    const [note, setNote] = useState("");
    function done() {
        setNote("Handoff recorded.");
        void list.load();
    }
    return (
        <div className="stack">
            <div className="actions">
                <h3>{storage ? "Expected arrivals" : "Collection manifest"}</h3>
                <Reload resource={list} />
            </div>
            {note && (
                <p role="status" className="notice">
                    {note}
                </p>
            )}
            <List resource={list} empty="No confirmed lines are scheduled.">
                {(rows) =>
                    rows.map((l) => {
                        const path = "/order-lines/" + l.orderLineId + "/";
                        return (
                            <details key={l.orderLineId}>
                                <summary>
                                    Line #{l.orderLineId} / {kg(l.grossG)} kg gross / {l.crates} crates / {words(l.state)}
                                </summary>
                                {storage ? (
                                    <>
                                        <p>
                                            {l.profileCode} from {l.storageFrom} to {l.storageUntil}
                                        </p>
                                        {l.state === "Held" &&
                                            (l.checklist?.length ? (
                                                <Action
                                                    label="Record intake"
                                                    run={(f) => ({
                                                        path: path + "storage-intake",
                                                        body: {
                                                            profileId: l.profileId,
                                                            answers: l.checklist!.map((question, i) => ({
                                                                question,
                                                                passed: f.has("check" + i),
                                                            })),
                                                        },
                                                    })}
                                                    done={done}
                                                >
                                                    {l.checklist.map((question, i) => (
                                                        <label className="check" key={i}>
                                                            <input required type="checkbox" name={"check" + i} />
                                                            {question}
                                                        </label>
                                                    ))}
                                                </Action>
                                            ) : (
                                                <p>
                                                    Intake requires the checklist for profile #{l.profileId}. Refresh to check
                                                    availability.
                                                </p>
                                            ))}
                                        {l.state === "Occupied" && (
                                            <Action
                                                label="Record release"
                                                confirm="Has this line physically left the bay?"
                                                run={() => ({ path: path + "storage-release", body: {} })}
                                                done={done}
                                            />
                                        )}
                                    </>
                                ) : (
                                    <>
                                        <p>
                                            {l.pickupPoint}, {kg(l.netG)} kg net
                                        </p>
                                        {l.state === "Held" && (
                                            <Action
                                                label="Record collection"
                                                confirm="Confirm that you have collected this produce."
                                                run={() => ({ path: path + "collection", body: {} })}
                                                done={done}
                                            />
                                        )}
                                        {l.canReturn && (
                                            <Action
                                                label="Record return"
                                                run={(f) => ({
                                                    path: path + "physical-return",
                                                    body: { evidence: required(f, "evidence") },
                                                })}
                                                done={done}
                                            >
                                                <Field label="Farmer handover evidence" name="evidence" maxLength={500} />
                                            </Action>
                                        )}
                                    </>
                                )}
                            </details>
                        );
                    })
                }
            </List>
        </div>
    );
}
function TripDetails({
    t,
    coordinator,
    edit,
    done,
}: {
    t: Trip;
    coordinator: boolean;
    edit: () => void;
    done: (message: string) => void;
}) {
    const open = t.status === "Open",
        dispatched = t.status === "Dispatched";
    return (
        <div className="stack">
            <p>
                Vehicle #{t.vehicleId} to {t.destination}. Pickup from {dateTime(t.pickupFromUtc)} to{" "}
                {dateTime(t.pickupToUtc)} (Dhaka).
            </p>
            {coordinator ? (
                <>
                    {open && (
                        <a className="link" href="#plans/new">
                            Create a shipment plan
                        </a>
                    )}
                    {dispatched && <Position tripId={t.tripId} />}
                    {(open || dispatched) && (
                        <details>
                            <summary>Cancel this trip</summary>
                            <Action
                                danger
                                label="Cancel trip"
                                confirm="Close this trip and end location sharing?"
                                run={(f) => {
                                    if (dispatched && !t.planIds?.length)
                                        throw new Error("Refresh to load all participating plans before cancellation.");
                                    return {
                                        path: "/trips/" + t.tripId + "/cancel",
                                        etag: version(t.etag),
                                        body: {
                                            reason: required(f, "reason"),
                                            ...(dispatched
                                                ? {
                                                    dispositions: t.planIds!.map((planId) => ({
                                                        planId,
                                                        disposition: required(f, "plan" + planId),
                                                    })),
                                                }
                                                : {}),
                                        },
                                    };
                                }}
                                done={() => done("Trip cancelled.")}
                            >
                                <Field label="Cancellation reason" name="reason" maxLength={500} />
                                {dispatched &&
                                    t.planIds?.map((plan) => (
                                        <Field
                                            key={plan}
                                            label={"Disposition for plan #" + plan}
                                            name={"plan" + plan}
                                            maxLength={240}
                                        />
                                    ))}
                            </Action>
                        </details>
                    )}
                </>
            ) : (
                <>
                    {open && (
                        <>
                            <div>
                                <button className="secondary" onClick={edit}>
                                    Edit trip
                                </button>
                            </div>
                            <Fares tripId={t.tripId} />
                        </>
                    )}
                    <Handling id={t.tripId} />
                    {dispatched && (
                        <details>
                            <summary>Change the assigned driver</summary>
                            <Action
                                label="Assign driver"
                                confirm="Change the driver and end the previous driver's location sharing?"
                                run={(f) => ({
                                    path: "/trips/" + t.tripId,
                                    method: "PATCH",
                                    etag: version(t.etag),
                                    body: {
                                        vehicleId: t.vehicleId,
                                        destination: t.destination,
                                        driverId: Number(required(f, "driver")),
                                        pickupFromUtc: t.pickupFromUtc,
                                        pickupToUtc: t.pickupToUtc,
                                        deliverFromUtc: t.deliverFromUtc,
                                        deliverToUtc: t.deliverToUtc,
                                        maxGrossG: t.maxGrossG,
                                        maxCrates: t.maxCrates,
                                        fareBudgetBdt: t.fareBudgetBdt,
                                    },
                                })}
                                done={() => done("Driver reassigned. The new driver can choose to share their location.")}
                            >
                                <Field
                                    label="New driver ID"
                                    name="driver"
                                    type="number"
                                    min={1}
                                    max={2147483647}
                                    defaultValue={t.driverId}
                                />
                            </Action>
                        </details>
                    )}
                    {(open || dispatched) && (
                        <Action
                            label={open ? "Dispatch trip" : "Complete trip"}
                            confirm={
                                open ? "Dispatch all collected lines on this trip?" : "End this trip and close tracking?"
                            }
                            run={() => ({
                                path: "/trips/" + t.tripId + (open ? "/dispatch" : "/complete"),
                                body: {},
                                etag: version(t.etag),
                            })}
                            done={() => done(open ? "Trip dispatched." : "Trip completed.")}
                        />
                    )}
                </>
            )}
        </div>
    );
}
export function Trips({ coordinator }: { coordinator: boolean }) {
    const [filter, setFilter] = useState(""),
        [current, setCurrent] = useState(""),
        [edit, setEdit] = useState(false),
        [message, setMessage] = useState("");
    const list = useList<Trip>("/trips" + filter);
    const trip = list.data?.items.find((t) => t.tripId === current);
    function open(id = "", editing = false) {
        setEdit(editing);
        setCurrent(id);
        setMessage("");
        window.scrollTo({ top: 0 });
    }
    function done(note: string) {
        open();
        setMessage(note);
        void list.load();
    }
    if (edit && !coordinator)
        return (
            <Panel title={trip ? "Edit trip #" + current : "New trip"} onClose={() => open()}>
                <TripForm trip={trip} done={() => done(trip ? "Trip updated." : "Trip published.")} />
            </Panel>
        );
    if (trip)
        return (
            <Panel title={"Trip #" + current} onClose={() => open()}>
                <TripDetails t={trip} coordinator={coordinator} edit={() => open(current, true)} done={done} />
            </Panel>
        );
    return (
        <Panel
            title={coordinator ? "Available trips" : "Trip board"}
            tools={
                <>
                    {!coordinator && (
                        <button className="primary" onClick={() => open("", true)}>
                            <Plus size={18} />
                            New trip
                        </button>
                    )}
                    <Reload resource={list} />
                </>
            }
        >
            {message && (
                <p className="notice" role="status">
                    {message}
                </p>
            )}
            {coordinator && (
                <form
                    className="tools"
                    onReset={() => setFilter("")}
                    onSubmit={(e) => {
                        e.preventDefault();
                        const f = new FormData(e.currentTarget),
                            start = text(f, "start"),
                            end = text(f, "end");
                        setFilter(
                            params({
                                destination: text(f, "destination"),
                                deliverFromUtc: start ? utc(start) : "",
                                deliverToUtc: end ? utc(end) : "",
                            }),
                        );
                    }}
                >
                    <Field label="Destination" name="destination" required={false} />
                    <Field type="datetime-local" name="start" label="Deliver from (Dhaka)" required={false} />
                    <Field type="datetime-local" name="end" label="Deliver until (Dhaka)" required={false} />
                    <button className="primary">Search</button>
                    <button type="reset" className="link">
                        Clear
                    </button>
                </form>
            )}
            <List
                resource={list}
                empty={
                    coordinator
                        ? "No assigned trips match your search."
                        : "No scheduled trips. Publish a trip to offer transport."
                }
            >
                {(rows) => (
                    <Ledger
                        headers={["Trip", "Destination", "Delivery (Dhaka)", "Free capacity", "Status", "Action"]}
                        rows={rows.map((t) => ({
                            id: t.tripId,
                            cells: [
                                "#" + t.tripId,
                                t.destination,
                                <span>
                                    {dateTime(t.deliverFromUtc)}
                                    <small>Until {dateTime(t.deliverToUtc)}</small>
                                </span>,
                                kg(t.freeGrossG) + " kg / " + t.freeCrates + " crates",
                                <Status state={t.status} />,
                                <button className="link" onClick={() => open(t.tripId)}>
                                    View trip
                                </button>,
                            ],
                        }))}
                    />
                )}
            </List>
        </Panel>
    );
}

function BayDay({ bay, onSave }: { bay: Bay; onSave: () => void }) {
    const [date, setDate] = useState("");
    const day = bay.days?.find((d) => d.localDate === date);
    return (
        <details>
            <summary>Publish or edit daily capacity</summary>
            <Action
                label={day ? "Update capacity" : "Publish day"}
                run={(f) => ({
                    path: "/storage-bays/" + bay.bayId + "/days/" + date,
                    method: "PUT",
                    createOnly: !day,
                    etag: day ? version(day.etag) : undefined,
                    body: { profileId: required(f, "profile"), ...limits(f) },
                })}
                done={onSave}
            >
                <Field
                    name="date"
                    label="Service day (Dhaka)"
                    type="date"
                    value={date}
                    onChange={(e) => setDate(e.target.value)}
                />
                <div key={date} className="form-grid">
                    <Id label="Handling profile ID" name="profile" defaultValue={day?.profileId} />
                    <Limits item={day} />
                </div>
            </Action>
        </details>
    );
}
export function Storage({ coordinator }: { coordinator: boolean }) {
    const [filter, setFilter] = useState(""),
        [create, setCreate] = useState(false),
        [notice, setNotice] = useState("");
    const list = useList<Bay>("/storage-bays" + filter);
    function done() {
        setCreate(false);
        setNotice("Storage availability updated.");
        void list.load();
    }
    if (create && !coordinator)
        return (
            <Panel title="New storage bay" onClose={() => setCreate(false)}>
                <Action
                    label="Publish bay"
                    run={(f) => ({
                        path: "/storage-bays",
                        body: { code: required(f, "code"), location: required(f, "location") },
                    })}
                    done={done}
                >
                    <div className="form-grid">
                        <Field name="code" label="Bay code" maxLength={40} />
                        <Field name="location" label="Location" maxLength={160} />
                    </div>
                </Action>
            </Panel>
        );
    return (
        <Panel
            title="Storage bays"
            tools={
                <>
                    {!coordinator && (
                        <button className="primary" onClick={() => setCreate(true)}>
                            <Plus size={18} />
                            New bay
                        </button>
                    )}
                    <Reload resource={list} />
                </>
            }
        >
            {notice && (
                <p className="notice" role="status">
                    {notice}
                </p>
            )}
            {coordinator && (
                <form
                    className="tools"
                    onReset={() => {
                        setFilter("");
                        setNotice("");
                    }}
                    onSubmit={(e) => {
                        e.preventDefault();
                        const f = new FormData(e.currentTarget);
                        try {
                            const from = text(f, "from"),
                                until = text(f, "until");
                            if (from && until) range(from, until);
                            setNotice("");
                            setFilter(
                                params({
                                    from,
                                    until,
                                    profileId: text(f, "profile"),
                                    grossG: text(f, "weight") ? grams(text(f, "weight")) : "",
                                    crates: text(f, "crates"),
                                }),
                            );
                        } catch (err) {
                            setNotice((err as Error).message);
                        }
                    }}
                >
                    <Field type="date" label="Arrival" name="from" required={false} />
                    <Field type="date" label="Checkout" name="until" required={false} />
                    <Id name="profile" label="Profile ID" required={false} />
                    <Weight name="weight" label="Gross load" required={false} />
                    <Field type="number" min={1} label="Crates" name="crates" required={false} />
                    <button className="primary">Search</button>
                    <button className="link" type="reset">
                        Clear
                    </button>
                </form>
            )}
            <List resource={list} empty="No storage bays available. Check the dates or try again later.">
                {(bays) =>
                    bays.map((b) => (
                        <article className="lined stack" key={b.bayId}>
                            <h3>
                                {b.code} / {b.location}
                            </h3>
                            {b.days?.length ? (
                                <Ledger
                                    headers={["Service date", "Bay-day ID", "Handling profile", "Available", "Crates"]}
                                    rows={b.days.map((d) => ({
                                        id: d.bayDayId,
                                        cells: [
                                            d.localDate,
                                            "#" + d.bayDayId,
                                            d.profileCode ? words(d.profileCode) : "#" + d.profileId,
                                            kg(d.freeGrossG) + " kg",
                                            d.freeCrates,
                                        ],
                                    }))}
                                />
                            ) : (
                                <p>No service days published.</p>
                            )}
                            {!coordinator && (
                                <>
                                    <BayDay bay={b} onSave={done} />
                                    <Handling id={b.bayId} storage />
                                </>
                            )}
                        </article>
                    ))
                }
            </List>
        </Panel>
    );
}