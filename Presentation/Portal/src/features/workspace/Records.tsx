"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import {
  ArrowRight,
  Boxes,
  ChevronRight,
  CircleAlert,
  FileText,
  FolderOpen,
  LockKeyhole,
  RefreshCw,
  Truck,
  X,
} from "lucide-react";
import { apiRequest, ApiError, previewRole } from "@/lib/api";
import { Settlement } from "../settlement/Settlement";
import { dateTime, errorText, kg } from "../shared/data";

type Plan = { planId: string; tripId: string; round: number; state: string };
type Order = {
  orderId: string;
  planId: string;
  requestId: string;
  state: string;
  confirmedAtUtc: string;
};
type Page<T> = { items: T[]; nextCursor: string | null };
type LoadState = "loading" | "ready" | "error";

function useRecords<T>(path: string, enabled: boolean) {
  const [rows, setRows] = useState<T[]>([]);
  const [cursor, setCursor] = useState<string | null>(null);
  const [state, setState] = useState<LoadState>("loading");
  const [loadingMore, setLoadingMore] = useState(false);
  const [last, setLast] = useState("");
  const [error, setError] = useState("");
  const generation = useRef(0);
  const load = useCallback(
    async (after: string | null = null) => {
      if (!enabled) return;
      const current = ++generation.current;
      setError("");
      if (after) setLoadingMore(true);
      else {
        setState("loading");
      }
      try {
        const { data } = await apiRequest<Page<T>>(
          path + (after ? "?cursor=" + encodeURIComponent(after) : ""),
        );
        if (current !== generation.current) return;
        setRows((previous) => (after ? [...previous, ...data.items] : data.items));
        setCursor(data.nextCursor);
        setLast(dateTime(new Date().toISOString()));
        setState("ready");
      } catch (e) {
        if (current !== generation.current) return;
        setError(errorText(e));
        if (e instanceof ApiError && [401, 403, 404].includes(e.status)) {
          setRows([]);
          setCursor(null);
          setLast("");
        }
        if (!after) setState("error");
      } finally {
        if (current === generation.current) setLoadingMore(false);
      }
    },
    [enabled, path],
  );
  useEffect(() => {
    void load();
    return () => {
      ++generation.current;
    };
  }, [load]);
  return { rows, cursor, state, error, load, loadingMore, last };
}

const states: Record<string, string> = {
  CancelPending: "Cancellation pending",
};
export function Status({ state }: { state: string }) {
  return <span className={"state state-" + state.toLowerCase()}>{states[state] || state}</span>;
}

export function PanelMessage({
  title,
  text,
  action,
  onAction,
  locked = false,
}: {
  title: string;
  text?: string;
  action?: string;
  onAction?: () => void;
  locked?: boolean;
}) {
  const Icon = locked ? LockKeyhole : FolderOpen;
  return (
    <div className="panel-message">
      <span className="empty-icon">
        <Icon size={23} strokeWidth={1.5} />
      </span>
      <strong>{title}</strong>
      {text && <p>{text}</p>}
      {action && (
        <button className="text-button" onClick={onAction}>
          {action}
          <ArrowRight size={14} />
        </button>
      )}
    </div>
  );
}

export function PlanList({
  authenticated,
  overview,
  onOpen,
  onCreate,
  onAll,
  onSignIn,
}: {
  authenticated: boolean;
  overview?: boolean;
  onOpen: (id: string) => void;
  onCreate: () => void;
  onAll: () => void;
  onSignIn: () => void;
}) {
  const list = useRecords<Plan>("/api/v1/plans", authenticated);
  const [filter, setFilter] = useState("");
  const shown = list.rows.filter((row) => !filter || row.state === filter);
  const display = overview ? shown.slice(0, 4) : shown;
  return (
    <section className="records panel" aria-label="Shipment plans">
      <div className="panel-head">
        <div className="panel-title">
          <span className="section-icon">
            <Boxes size={18} />
          </span>
          <h2>{overview ? "Your shipment plans" : "Shipment plans"}</h2>
        </div>
        {overview ? (
          <button className="subtle-link" onClick={onAll}>
            View all <ArrowRight size={15} />
          </button>
        ) : (
          <select
            aria-label="Filter loaded plans by status"
            value={filter}
            onChange={(e) => setFilter(e.target.value)}
          >
            <option value="">All statuses</option>
            {["Draft", "Quoted", "Confirmed", "CancelPending", "Cancelled", "Completed"].map((s) => (
              <option key={s} value={s}>
                {states[s] || s}
              </option>
            ))}
          </select>
        )}
      </div>
      {!authenticated ? (
        <PanelMessage
          locked
          title="Your plans are private"
          text="Sign in to view the shipments assigned to you."
          action="Sign in"
          onAction={onSignIn}
        />
      ) : list.state === "loading" && !list.rows.length ? (
        <div className="inline-info" role="status">
          Loading shipment plans…
        </div>
      ) : list.state === "error" && !list.rows.length ? (
        <div className="inline-info" role="alert">
          {list.error} <button onClick={() => void list.load()}>Retry</button>
        </div>
      ) : display.length === 0 ? (
        <PanelMessage
          title={filter ? "No matching plans on this page" : "No shipment plans yet"}
          text={!filter ? "Create a plan for requests that share a trip." : undefined}
          action={!filter ? "Create a plan" : undefined}
          onAction={onCreate}
        />
      ) : (
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Plan</th>
                <th>Trip</th>
                <th>Round</th>
                <th>Status</th>
                <th>
                  <span className="sr-only">Open plan</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {display.map((p) => (
                <tr key={p.planId}>
                  <td>
                    <button className="record-link" onClick={() => onOpen(p.planId)}>
                      Plan #{p.planId}
                    </button>
                  </td>
                  <td>#{p.tripId}</td>
                  <td>{p.round || "—"}</td>
                  <td>
                    <Status state={p.state} />
                  </td>
                  <td>
                    <button
                      className="row-go"
                      aria-label={"Open plan " + p.planId}
                      onClick={() => onOpen(p.planId)}
                    >
                      <ChevronRight size={16} />
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {authenticated && !overview && list.cursor && (
        <button
          className="load-more"
          disabled={list.loadingMore}
          onClick={() => void list.load(list.cursor)}
        >
          {list.loadingMore ? "Loading…" : "Load more plans"}
        </button>
      )}
      {list.error && list.rows.length > 0 && (
        <p role="alert" className="inline-info">
          {list.error} Showing records last updated {list.last} (Dhaka).
          <button className="link" onClick={() => void list.load()}>
            Retry
          </button>
        </p>
      )}
    </section>
  );
}

type Detail = Order & {
  destination: string;
  tripId: string;
  lines: {
    orderLineId: string;
    farmLabel: string;
    netG: string;
    produceValueBdt: string;
    freightShareBdt: string;
  }[];
  milestones: { orderLineId: string; kind: string; atUtc: string }[];
  settlement: { balanceDueBdt: string | null; advancesPaidBdt: string | null };
};

export function OrdersList({ onPlan }: { onPlan: (id: string) => void }) {
  const list = useRecords<Order>("/api/v1/orders", true);
  const [selection, setSelection] = useState("");
  const [detail, setDetail] = useState<Detail | null>(null);
  const [error, setError] = useState("");
  const [retry, setRetry] = useState(0);
  useEffect(() => {
    let alive = true;
    setDetail(null);
    setError("");
    if (selection)
      apiRequest<Detail>("/api/v1/orders/" + encodeURIComponent(selection))
        .then((r) => {
          if (alive) setDetail(r.data);
        })
        .catch((e) => {
          if (alive) setError(e.message);
        });
    return () => {
      alive = false;
    };
  }, [selection, retry]);
  return (
    <>
      <section className="records panel">
        <div className="panel-head">
          <div className="panel-title">
            <span className="section-icon">
              <Truck size={18} />
            </span>
            <h2>Confirmed orders</h2>
          </div>
          <button className="row-go" onClick={() => void list.load()} aria-label="Refresh orders">
            <RefreshCw size={16} />
          </button>
        </div>
        {list.error && (
          <p className="inline-info" role="alert">
            {list.error} {list.last && "Showing records last updated " + list.last + " (Dhaka)."}
          </p>
        )}
        {list.state === "loading" && !list.rows.length ? (
          <p className="inline-info">Loading orders…</p>
        ) : (
          (list.state === "ready" || list.rows.length > 0) &&
          (list.rows.length === 0 ? (
            <PanelMessage
              title="No confirmed orders yet"
              text="Orders appear once an accepted plan is confirmed."
            />
          ) : (
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Order</th>
                    <th>Plan</th>
                    <th>Request</th>
                    <th>Status</th>
                  </tr>
                </thead>
                <tbody>
                  {list.rows.map((o) => (
                    <tr key={o.orderId}>
                      <td>
                        <button className="record-link" onClick={() => setSelection(o.orderId)}>
                          Order #{o.orderId}
                        </button>
                      </td>
                      <td>
                        <button className="record-link" onClick={() => onPlan(o.planId)}>
                          #{o.planId}
                        </button>
                      </td>
                      <td>#{o.requestId}</td>
                      <td>
                        <Status state={o.state} />
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ))
        )}
        {list.cursor && (
          <button
            className="load-more"
            disabled={list.loadingMore}
            onClick={() => void list.load(list.cursor)}
          >
            Load more orders
          </button>
        )}
      </section>
      {selection && (
        <section className="records panel" aria-live="polite">
          <div className="panel-head">
            <h2>Order #{selection}</h2>
            <button className="row-go" aria-label="Close order" onClick={() => setSelection("")}>
              <X size={18} />
            </button>
          </div>
          {error ? (
            <div className="inline-info">
              <CircleAlert size={16} />
              {error}
              <button onClick={() => setRetry((r) => r + 1)}>Retry</button>
            </div>
          ) : !detail ? (
            <p className="inline-info">Loading order…</p>
          ) : (
            <div className="detail-body">
              <h3>{detail.destination}</h3>
              <p>
                Trip #{detail.tripId} / Plan #{detail.planId}
              </p>
              {detail.lines.map((l) => (
                <p key={l.orderLineId}>
                  {l.farmLabel} / {kg(l.netG)} kg / produce BDT {l.produceValueBdt} / freight BDT{" "}
                  {l.freightShareBdt}
                </p>
              ))}
              <h3>Milestones</h3>
              {detail.milestones.map((m) => (
                <p key={m.orderLineId + m.kind + m.atUtc}>
                  {m.kind} / Line #{m.orderLineId} /{" "}
                  {new Date(/Z$|[+-]\d\d:\d\d$/i.test(m.atUtc) ? m.atUtc : m.atUtc + "Z").toLocaleString(
                    "en-GB",
                    {
                      timeZone: "Asia/Dhaka",
                    },
                  )}
                </p>
              ))}
              {detail.settlement.balanceDueBdt != null && (
                <p>Balance due / BDT {detail.settlement.balanceDueBdt}</p>
              )}
              <Settlement order={detail} onChanged={() => setRetry((r) => r + 1)} />
            </div>
          )}
        </section>
      )}
    </>
  );
}

type Quote = {
  quoteVersionId: string;
  planId: string;
  requestId: string;
  round: number;
  accepted: boolean;
  destination: string;
  totalBdt: string;
  dueNowBdt: string;
  lines: { quoteLineId: string; farmLabel: string; netG: string }[];
};
export function CoordinatorQuotes({ onPlan }: { onPlan: (id: string) => void }) {
  const [id, setId] = useState(previewRole() ? "41" : ""),
    [active, setActive] = useState(previewRole() ? "41" : ""),
    [attempt, reload] = useState(0);
  const [quote, setQuote] = useState<Quote | null>(null),
    [error, setError] = useState("");
  useEffect(() => {
    let alive = true;
    setQuote(null);
    setError("");
    if (active)
      apiRequest<Quote>("/api/v1/quote-versions/" + active)
        .then((r) => {
          if (alive) setQuote(r.data);
        })
        .catch((e) => {
          if (alive) setError(e.message);
        });
    return () => {
      alive = false;
    };
  }, [active, attempt]);
  return (
    <section className="records panel">
      <div className="panel-head">
        <div className="panel-title">
          <span className="section-icon">
            <FileText size={18} />
          </span>
          <h2>Find a quote</h2>
        </div>
      </div>
      <div className="detail-body">
        <form
          className="lookup"
          onSubmit={(e) => {
            e.preventDefault();
            setActive(id);
            reload((v) => v + 1);
          }}
        >
          <label htmlFor="quote-key">Quote version ID</label>
          <div>
            <input
              required
              id="quote-key"
              value={id}
              pattern="[1-9][0-9]*"
              inputMode="numeric"
              onChange={(e) => setId(e.target.value)}
              placeholder="41"
            />
            <button className="primary">Find quote</button>
          </div>
        </form>
        {error ? (
          <p role="alert" className="inline-info">
            {error}
          </p>
        ) : active && !quote ? (
          <p aria-live="polite">Loading quote…</p>
        ) : null}
        {quote && (
          <div className="quote-result">
            <h3>Quote #{quote.quoteVersionId}</h3>
            <p>
              {quote.destination} / Round {quote.round} ·{" "}
              {quote.accepted ? "Accepted" : "Awaiting buyer consent"}
            </p>
            <p>
              Total BDT {quote.totalBdt} / Due now BDT {quote.dueNowBdt}
            </p>
            {quote.lines.map((l) => (
              <p key={l.quoteLineId}>
                {l.farmLabel} / {kg(l.netG)} kg
              </p>
            ))}
            <button className="text-button" onClick={() => onPlan(quote.planId)}>
              Open plan #{quote.planId}
              <ArrowRight size={15} />
            </button>
          </div>
        )}
      </div>
    </section>
  );
}
