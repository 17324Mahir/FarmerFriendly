import { useState } from "react";
import { Plus, Search } from "lucide-react";
import { type Session } from "@/lib/api";
import { Action, Amount, Field, Ledger, List, Panel, Read, Reload, Weight } from "../shared/Controls";
import { CropGradeFields } from "../shared/ReferenceSelects";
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
  useRead,
  utc,
  version,
  words,
} from "../shared/data";
import { idList, positiveId } from "../planning/planning";
import { Status } from "../workspace/Records";
import { previewLink } from "../workspace/Home";

type Crop = { cropId: string; gradeId: string; cropName?: string; gradeCode?: string };
type Lot = Crop & {
  lotId: string;
  farmLabel?: string;
  availableG: string;
  pricePerKg: string;
  paymentTerm: string;
  advancePercent?: string;
  pickupPoint?: string;
  pickupStartUtc: string;
  pickupEndUtc: string;
  packingDetails?: string;
  publicationState: string;
  etag?: string;
};
export type RequestSummary = Crop & {
  requestId: string;
  requestedG: string;
  deliveryStartUtc: string;
  deliveryEndUtc: string;
  status: string;
  assignedCoordinatorId?: number | null;
  etag?: string;
};
type RequestRow = RequestSummary & {
  destination?: string;
  storageFrom?: string | null;
  storageUntil?: string | null;
  lotIds?: string[];
};
function cropData(f: FormData) {
  return {
    cropId: positiveId(text(f, "crop"), "the crop ID"),
    gradeId: positiveId(text(f, "grade"), "the grade ID"),
  };
}
function CropName({ crop }: { crop: Crop }) {
  return (
    <span>
      <strong>{crop.cropName || "Crop #" + crop.cropId}</strong>
      <small>Grade {crop.gradeCode || "#" + crop.gradeId}</small>
    </span>
  );
}
function WindowFields({ pickup, start, end }: { pickup?: boolean; start?: string; end?: string }) {
  const label = pickup ? "Pickup" : "Delivery";
  return (
    <>
      <Field
        type="datetime-local"
        label={label + " from (Dhaka)"}
        name="start"
        defaultValue={local(start)}
      />
      <Field type="datetime-local" label={label + " until (Dhaka)"} name="end" defaultValue={local(end)} />
    </>
  );
}
function LotForm({ lot, done }: { lot?: Lot; done: () => void }) {
  const [term, setTerm] = useState(lot?.paymentTerm || "CashOnDelivery");
  const [cropId, setCropId] = useState(lot?.cropId ?? "");
  const [gradeId, setGradeId] = useState(lot?.gradeId ?? "");
  return (
    <Action
      label={lot ? "Save changes" : "Publish lot"}
      run={(f) => {
        const start = utc(text(f, "start")),
          end = utc(text(f, "end"));
        range(start, end);
        const pct = term === "ProduceAdvance" ? decimal(text(f, "percent")) : null;
        if (pct && (+pct <= 0 || +pct > 100))
          throw new Error("The advance must be greater than zero and at most 100%.");
        return {
          path: lot ? "/lots/" + lot.lotId : "/lots",
          method: lot ? "PATCH" : "POST",
          etag: lot ? version(lot.etag) : undefined,
          body: {
            ...cropData(f),
            availableG: grams(text(f, "quantity"), !!lot),
            pricePerKg: decimal(text(f, "price")),
            paymentTerm: term,
            advancePercent: pct,
            pickupPoint: required(f, "location"),
            pickupStartUtc: start,
            pickupEndUtc: end,
            packingDetails: text(f, "packing") || null,
          },
        };
      }}
      done={done}
    >
      <div className="form-grid">
        <CropGradeFields
          cropId={cropId}
          gradeId={gradeId}
          onCropChange={setCropId}
          onGradeChange={setGradeId}
          cropName={lot?.cropName}
          gradeCode={lot?.gradeCode}
        />
        <Weight
          name="quantity"
          label="Unallocated stock"
          defaultValue={lot ? kg(lot.availableG) : undefined}
        />
        <Amount name="price" label="Price per kg" defaultValue={lot?.pricePerKg} />
        <label>
          Payment terms
          <select value={term} onChange={(e) => setTerm(e.target.value)}>
            {["CashOnDelivery", "ProduceAdvance", "FreightOnlyAdvance"].map((t) => (
              <option key={t} value={t}>
                {words(t)}
              </option>
            ))}
          </select>
        </label>
        {term === "ProduceAdvance" && (
          <Field
            label="Advance (%)"
            name="percent"
            type="number"
            min=".01"
            max="100"
            step=".01"
            defaultValue={lot?.advancePercent}
          />
        )}
        <Field name="location" label="Pickup point" maxLength={240} defaultValue={lot?.pickupPoint} />
        <WindowFields pickup start={lot?.pickupStartUtc} end={lot?.pickupEndUtc} />
        <Field
          name="packing"
          label="Packing details (optional)"
          maxLength={240}
          required={false}
          defaultValue={lot?.packingDetails}
        />
      </div>
    </Action>
  );
}
function RequestForm({ lot, order, done }: { lot?: Lot; order?: RequestRow; done: () => void }) {
  const [store, setStore] = useState(!!order?.storageFrom);
  const current = order ?? lot;
  const [cropId, setCropId] = useState(current?.cropId ?? "");
  const [gradeId, setGradeId] = useState(current?.gradeId ?? "");
  return (
    <Action
      label={order ? "Update request" : "Send request"}
      run={(f) => {
        const start = utc(text(f, "start")),
          end = utc(text(f, "end"));
        range(start, end);
        const from = text(f, "from"),
          until = text(f, "until");
        if (store) range(from, until);
        const lots = text(f, "sources") ? idList(text(f, "sources")) : [];
        return {
          path: order ? "/requests/" + order.requestId : "/requests",
          method: order ? "PATCH" : "POST",
          etag: order ? version(order.etag) : undefined,
          body: {
            ...cropData(f),
            requestedG: grams(text(f, "quantity")),
            destination: required(f, "destination"),
            deliveryStartUtc: start,
            deliveryEndUtc: end,
            storageFrom: from || null,
            storageUntil: until || null,
            lotIds: lots,
          },
        };
      }}
      done={done}
    >
      <p className="muted">Stock stays available until the coordinator confirms a plan.</p>
      <div className="form-grid">
        <CropGradeFields
          cropId={cropId}
          gradeId={gradeId}
          onCropChange={setCropId}
          onGradeChange={setGradeId}
          cropName={current?.cropName}
          gradeCode={current?.gradeCode}
        />
        <Weight
          name="quantity"
          label="Requested weight"
          defaultValue={order ? kg(order.requestedG) : undefined}
        />
        <Field
          name="destination"
          label="Delivery destination"
          maxLength={240}
          defaultValue={order?.destination}
        />
        <WindowFields start={order?.deliveryStartUtc} end={order?.deliveryEndUtc} />
        <Field
          label="Preferred lot IDs (optional, comma separated)"
          name="sources"
          required={false}
          defaultValue={order?.lotIds?.join(", ") ?? lot?.lotId}
        />
        <label className="check">
          <input type="checkbox" checked={store} onChange={(e) => setStore(e.target.checked)} />
          Include storage before delivery
        </label>
        {store && (
          <>
            <Field label="Storage arrival" name="from" type="date" defaultValue={order?.storageFrom ?? ""} />
            <Field label="Checkout" name="until" type="date" defaultValue={order?.storageUntil ?? ""} />
          </>
        )}
      </div>
    </Action>
  );
}
function useEditor<T>() {
  const [editing, setEditing] = useState<T | "new" | null>(null);
  const [notice, setNotice] = useState("");
  function open(row: T | "new" | null) {
    setNotice("");
    setEditing(row);
    window.scrollTo({ top: 0 });
  }
  function finish(message: string) {
    open(null);
    setNotice(message);
  }
  return { editing, open, finish, notice };
}
export function Market({ own, user, signIn }: { own: boolean; user: Session["user"]; signIn: () => void }) {
  const [filter, setFilter] = useState("");
  const [filterCrop, setFilterCrop] = useState("");
  const [filterGrade, setFilterGrade] = useState("");
  const list = useList<Lot>(own ? "/farmers/" + user!.id + "/lots" : "/lots" + filter);
  const { editing, open, finish, notice } = useEditor<Lot>();
  const [searchError, setSearchError] = useState("");
  const buyer = user?.role === "Buyer";
  const update = (message: string) => {
    finish(message);
    void list.load();
  };
  if (editing) {
    const lot = editing === "new" ? undefined : editing;
    return (
      <Panel
        title={own ? (lot ? "Edit lot #" + lot.lotId : "Publish produce") : "Request produce"}
        onClose={() => open(null)}
      >
        {own ? (
          <>
            <LotForm lot={lot} done={() => update(lot ? "Lot updated." : "Lot published.")} />
            {lot && (
              <details>
                <summary>Withdraw this lot</summary>
                <Action
                  label="Withdraw lot"
                  danger
                  confirm="Withdraw all remaining stock? This listing cannot be reopened."
                  run={() => ({
                    path: "/lots/" + lot.lotId + "/withdraw",
                    etag: version(lot.etag),
                    body: {},
                  })}
                  done={() => update("Lot withdrawn.")}
                />
              </details>
            )}
          </>
        ) : (
          <RequestForm lot={lot} done={() => finish("Request sent. Open Requests to follow it.")} />
        )}
      </Panel>
    );
  }
  return (
    <Panel
      title={own ? "Harvest listings" : "Available produce"}
      tools={
        <>
          {own && (
            <button className="primary" onClick={() => open("new")}>
              <Plus size={18} />
              Publish lot
            </button>
          )}
          {buyer && (
            <button className="primary" onClick={() => open("new")}>
              <Plus size={18} />
              New request
            </button>
          )}
          <Reload resource={list} />
        </>
      }
    >
      {notice && (
        <p className="notice" role="status">
          {notice}
          {buyer && (
            <a className="link" href="#requests">
              View requests
            </a>
          )}
        </p>
      )}
      {!own && (
        <form
          className="tools"
          onReset={() => {
            setFilter("");
            setFilterCrop("");
            setFilterGrade("");
            setSearchError("");
          }}
          onSubmit={(e) => {
            e.preventDefault();
            setSearchError("");
            try {
              const f = new FormData(e.currentTarget),
                start = text(f, "start"),
                end = text(f, "end");
              if (start && end) range(start, end);
              setFilter(
                params({
                  cropId: text(f, "crop"),
                  gradeId: text(f, "grade"),
                  pickupFromUtc: start ? utc(start) : "",
                  pickupUntilUtc: end ? utc(end) : "",
                }),
              );
            } catch (e) {
              setSearchError((e as Error).message);
            }
          }}
        >
          <CropGradeFields
            cropId={filterCrop}
            gradeId={filterGrade}
            onCropChange={setFilterCrop}
            onGradeChange={setFilterGrade}
            required={false}
          />
          <Field type="datetime-local" name="start" label="Pickup from (Dhaka)" required={false} />
          <Field type="datetime-local" name="end" label="Pickup until (Dhaka)" required={false} />
          <button type="submit" className="primary">
            <Search size={16} />
            Filter
          </button>
          <button className="link" type="reset">
            Clear
          </button>
        </form>
      )}
      {searchError && (
        <p className="problem" role="alert">
          {searchError}
        </p>
      )}
      <List
        resource={list}
        empty={
          own
            ? "You haven’t listed any produce. Publish a lot to offer it to buyers."
            : "No produce matches this search. Try a wider pickup window."
        }
      >
        {(rows) => (
          <Ledger
            headers={["Produce", "Lot", "Available", "Per kg", "Payment", "Pickup in Dhaka time", "Action"]}
            rows={rows.map((l) => ({
              id: l.lotId,
              cells: [
                <CropName crop={l} />,
                <span>
                  #{l.lotId}
                  <small>{l.farmLabel}</small>
                </span>,
                l.availableG === "0" ? "Sold out" : kg(l.availableG) + " kg",
                money(l.pricePerKg),
                words(l.paymentTerm) + (l.advancePercent ? " (" + l.advancePercent + "%)" : ""),
                <span>
                  {dateTime(l.pickupStartUtc)}
                  <small>Until {dateTime(l.pickupEndUtc)}</small>
                </span>,
                own ? (
                  l.publicationState === "Withdrawn" ? (
                    <Status state="Withdrawn" />
                  ) : (
                    <button className="link" onClick={() => open(l)}>
                      Manage
                    </button>
                  )
                ) : buyer ? (
                  <button className="link" disabled={l.availableG === "0"} onClick={() => open(l)}>
                    Request
                  </button>
                ) : !user ? (
                  <button className="link" onClick={signIn}>
                    Sign in to request
                  </button>
                ) : (
                  <Status state={l.publicationState || "Published"} />
                ),
              ],
            }))}
          />
        )}
      </List>
      {!user && (
        <p className="role-note">
          Explore the sample catalogue without an account.{" "}
          <a className="link" href={previewLink("Buyer")}>
            Preview as buyer
          </a>
        </p>
      )}
    </Panel>
  );
}
function EditRequest({ row, done }: { row: RequestRow; done: (message: string) => void }) {
  const detail = useRead<RequestRow>("/requests/" + row.requestId);
  return (
    <Read resource={detail}>
      {(r) => (
        <>
          <RequestForm
            order={{ ...r, etag: detail.etag ?? r.etag ?? row.etag }}
            done={() => done("Request updated.")}
          />
          <details>
            <summary>Cancel this request</summary>
            <Action
              danger
              label="Cancel request"
              confirm="Cancel this request? Any current quote will become invalid."
              run={() => ({
                path: "/requests/" + r.requestId + "/cancel",
                etag: version(detail.etag ?? r.etag ?? row.etag),
                body: {},
              })}
              done={() => done("Request cancelled.")}
            />
          </details>
        </>
      )}
    </Read>
  );
}
function AssignedRequest({ requestId, close }: { requestId: string; close: () => void }) {
  const detail = useRead<RequestRow>("/requests/" + requestId);
  return (
    <Panel title={"Request #" + requestId} onClose={close} tools={<Reload resource={detail} />}>
      <Read resource={detail}>
        {(r) => (
          <div className="detail-body">
            <div className="actions">
              <CropName crop={r} />
              <strong>{kg(r.requestedG)} kg</strong>
              <Status state={r.status} />
            </div>
            <dl className="balances">
              <div><dt>Destination</dt><dd>{r.destination}</dd></div>
              <div>
                <dt>Delivery in Dhaka time</dt>
                <dd>{dateTime(r.deliveryStartUtc)} to {dateTime(r.deliveryEndUtc)}</dd>
              </div>
              <div><dt>Storage</dt><dd>{r.storageFrom ? r.storageFrom + " to " + r.storageUntil : "None"}</dd></div>
              <div><dt>Preferred lots</dt><dd>{r.lotIds?.length ? "#" + r.lotIds.join(", #") : "None"}</dd></div>
            </dl>
            {r.status === "Open" && <div><a className="primary" href="#plans/new">Create a plan</a></div>}
          </div>
        )}
      </Read>
    </Panel>
  );
}

export function Requests({ coordinator }: { coordinator: boolean }) {
  const list = useList<RequestRow>("/requests");
  const { editing, open, finish, notice } = useEditor<RequestRow>();
  function done(message: string) {
    finish(message);
    void list.load();
  }
  if (coordinator && editing && editing !== "new")
    return <AssignedRequest requestId={editing.requestId} close={() => open(null)} />;
  if (editing)
    return (
      <Panel
        title={editing === "new" ? "New request" : "Edit request #" + editing.requestId}
        onClose={() => open(null)}
      >
        {editing === "new" ? (
          <RequestForm done={() => done("Request sent.")} />
        ) : (
          <EditRequest row={editing} done={done} />
        )}
      </Panel>
    );
  return (
    <Panel
      title={coordinator ? "Request queue" : "My requests"}
      tools={
        <>
          {!coordinator && (
            <button className="primary" onClick={() => open("new")}>
              <Plus size={18} />
              New request
            </button>
          )}
          <Reload resource={list} />
        </>
      }
    >
      {coordinator && (
        <p className="role-note">Claim a request to see its destination, storage dates and preferred lots.</p>
      )}
      {notice && (
        <p className="notice" role="status">
          {notice}
          {coordinator && (
            <a className="link" href="#plans/new">
              Create a plan
            </a>
          )}
        </p>
      )}
      <List
        resource={list}
        empty={
          coordinator
            ? "No open requests are waiting for assignment."
            : "No requests yet. Choose produce in the marketplace or start a new request."
        }
      >
        {(rows) => (
          <Ledger
            headers={[
              "Request",
              "Produce",
              "Net weight",
              ...(coordinator ? [] : ["Destination"]),
              "Delivery in Dhaka time",
              ...(coordinator ? [] : ["Storage"]),
              "Status",
              "Action",
            ]}
            rows={rows.map((r) => ({
              id: r.requestId,
              cells: [
                "#" + r.requestId,
                <CropName crop={r} />,
                kg(r.requestedG) + " kg",
                ...(coordinator ? [] : [r.destination]),
                <span>
                  {dateTime(r.deliveryStartUtc)}
                  <small>Until {dateTime(r.deliveryEndUtc)}</small>
                </span>,
                ...(coordinator ? [] : [r.storageFrom ? r.storageFrom + " to " + r.storageUntil : "None"]),
                <Status state={r.status} />,
                coordinator ? (
                  r.assignedCoordinatorId ? (
                    <div className="actions">
                      <button className="link" onClick={() => open(r)}>View details</button>
                      {r.status === "Open" && <a href="#plans/new" className="link">Plan</a>}
                    </div>
                  ) : r.status === "Open" ? (
                    <Action
                      label="Claim"
                      run={() => ({
                        path: "/requests/" + r.requestId + "/claim",
                        etag: version(r.etag),
                        body: {},
                      })}
                      done={() => done("Request #" + r.requestId + " assigned to you.")}
                    />
                  ) : null
                ) : (
                  <div className="actions">
                    {r.status === "Open" && (
                      <button className="link" onClick={() => open(r)}>
                        Edit
                      </button>
                    )}
                    <a className="link" href={"#quotes/" + r.requestId}>
                      Quotes
                    </a>
                  </div>
                ),
              ],
            }))}
          />
        )}
      </List>
    </Panel>
  );
}
