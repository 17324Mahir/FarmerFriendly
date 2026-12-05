"use client";

import { Fragment, useEffect, useRef, useState, type FormEvent } from "react";
import { apiRequest, newKey } from "../../lib/api";
import styles from "./buyer.module.css";

type View = "quotes" | "orders";
type Page<T> = { items: T[]; nextCursor: string | null };
type Source = {
  quoteLineId: string; lotId: string; farmLabel: string; pickupPoint: string; netG: string; grossG: string;
  crates: number; termCode: string; produceAdvancePct: string | null; pricePerKgBdt: string; produceValueBdt: string;
  freightShareBdt: string; storageFeeBdt: string; advanceDueBdt: string;
  storageDays: { bayDayId: string; date: string; bayId: string; feeBdt: string }[];
};
type Quote = {
  quoteVersionId: string; requestId: string; round: number; destination: string; deliveryStartUtc: string;
  deliveryEndUtc: string; accepted: boolean; lines: Source[]; produceValueBdt: string; freightShareBdt: string;
  storageFeeBdt: string; dueNowBdt: string; totalBdt: string; expectedDeliveryBalanceBdt: string;
};
type Order = { orderId: string; planId: string; requestId: string; state: string; confirmedAtUtc: string };
type Detail = Order & {
  destination: string; deliveryStartUtc: string; deliveryEndUtc: string; lines: (Source & { orderLineId: string })[];
  milestones: { orderLineId: string; kind: string; atUtc: string }[];
  settlement: { receiptIssued: boolean; advancesPaidBdt: string; balanceDueBdt: string | null; refundableCreditBdt: string };
};

const dateTime = new Intl.DateTimeFormat("en-GB", { dateStyle: "medium", timeStyle: "short", timeZone: "Asia/Dhaka" });
function dhaka(value: string) {
  // SQL Server datetime2 can arrive without a suffix. The endpoint fields are UTC.
  return dateTime.format(new Date(/Z$|[+-]\d\d:\d\d$/i.test(value) ? value : value + "Z"));
}
function amount(value: string) {
  const [whole, decimals] = value.split(".");
  return "৳" + whole.replace(/\B(?=(\d{3})+(?!\d))/g, ",") + (decimals === "00" ? "" : "." + decimals);
}
function kg(grams: string) {
  const value = grams.padStart(4, "0");
  const fractional = value.slice(-3).replace(/0+$/, "");
  return value.slice(0, -3) + (fractional ? "." + fractional : "") + " kg";
}
function humanize(value: string) { return value.replace(/([a-z])([A-Z])/g, "$1 $2"); }
function message(error: unknown) { return error instanceof Error ? error.message : "Please try again."; }

function Amounts({ items }: { items: [string, string][] }) {
  return <dl className={styles.amounts}>{items.map(([label, value]) => <Fragment key={label}><dt>{label}</dt><dd>{value}</dd></Fragment>)}</dl>;
}

function SourceLines({ lines }: { lines: Source[] }) {
  return <div className={styles.sources}>{lines.map(line => <div className={styles.source} key={line.quoteLineId}>
    <div><strong>{line.farmLabel}</strong> <span>· Lot #{line.lotId}</span></div>
    <p>{kg(line.netG)} net · {kg(line.grossG)} gross · {line.crates} crates · {amount(line.pricePerKgBdt)}/kg</p>
    <p>{line.pickupPoint} · {humanize(line.termCode)}{line.produceAdvancePct ? " (" + line.produceAdvancePct + "%)" : ""}</p>
    <Amounts items={[["Produce", amount(line.produceValueBdt)], ["Freight", amount(line.freightShareBdt)], ["Storage", amount(line.storageFeeBdt)], ["Advance", amount(line.advanceDueBdt)]]} />
    {line.storageDays.map(day => <p key={day.bayDayId}>Storage bay #{day.bayId} · {day.date} · {amount(day.feeBdt)}</p>)}
  </div>)}</div>;
}

function QuoteLookup() {
  const [lookup, setLookup] = useState<"request" | "quote">("request");
  const [input, setInput] = useState("");
  const [requestId, setRequestId] = useState("");
  const [items, setItems] = useState<Quote[]>([]);
  const [cursor, setCursor] = useState<string | null>(null);
  const [searched, setSearched] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const keys = useRef(new Map<string, string>());

  async function find(event: FormEvent) {
    event.preventDefault();
    if (busy) return;
    setBusy(true); setError(""); setItems([]); setCursor(null); setSearched(false);
    try {
      const id = input.trim();
      if (lookup === "quote") {
        const result = await apiRequest<Quote>("/api/v1/quote-versions/" + id);
        setItems([result.data]);
      } else {
        const result = await apiRequest<Page<Quote>>("/api/v1/requests/" + id + "/quotes");
        setItems(result.data.items); setCursor(result.data.nextCursor); setRequestId(id);
      }
      setSearched(true);
    } catch (cause) { setError(message(cause)); }
    finally { setBusy(false); }
  }

  async function more() {
    if (!cursor || busy) return;
    setBusy(true); setError("");
    try {
      const { data } = await apiRequest<Page<Quote>>("/api/v1/requests/" + requestId + "/quotes?cursor=" + encodeURIComponent(cursor));
      setItems(prior => [...prior, ...data.items]); setCursor(data.nextCursor);
    } catch (cause) { setError(message(cause)); }
    finally { setBusy(false); }
  }

  async function accept(quote: Quote) {
    if (busy) return;
    setBusy(true); setError("");
    try {
      const id = quote.quoteVersionId;
      const key = keys.current.get(id) || newKey();
      keys.current.set(id, key);
      await apiRequest("/api/v1/quote-versions/" + id + "/accept", { method: "POST", body: {}, key });
      setItems(prior => prior.map(item => item.quoteVersionId === id ? { ...item, accepted: true } : item));
    } catch (cause) { setError(message(cause)); }
    finally { setBusy(false); }
  }

  return <section className={styles.section}>
    <h2>My quotes</h2>
    <form onSubmit={find} className={styles.lookup}>
      <label>Find by<select value={lookup} onChange={e => setLookup(e.target.value as typeof lookup)}><option value="request">Request ID</option><option value="quote">Quote version ID</option></select></label>
      <label>{lookup === "request" ? "Request ID" : "Quote version ID"}<input type="text" inputMode="numeric" pattern="[1-9][0-9]*" maxLength={19} required value={input} onChange={e => setInput(e.target.value)} /></label>
      <button type="submit" className={styles.primary} disabled={busy}>Find quotes</button>
    </form>
    {error && <p role="alert" className={styles.error}>{error}</p>}
    {searched && !items.length && <p className={styles.empty}>This request has no quotes yet.</p>}
    {items.map(quote => <article className={styles.card} key={quote.quoteVersionId}>
      <div className={styles.heading}><div><h3>Quote #{quote.quoteVersionId}</h3><p>Request #{quote.requestId} · Round {quote.round}</p></div>
        <span className={styles.status}>{quote.accepted ? "Accepted" : "Unaccepted"}</span></div>
      <p><strong>{quote.destination}</strong> · {dhaka(quote.deliveryStartUtc)} to {dhaka(quote.deliveryEndUtc)} (Dhaka)</p>
      <SourceLines lines={quote.lines}/>
      <Amounts items={[["Produce", amount(quote.produceValueBdt)], ["Freight", amount(quote.freightShareBdt)], ["Storage", amount(quote.storageFeeBdt)], ["Total", amount(quote.totalBdt)], ["Due now", amount(quote.dueNowBdt)], ["Expected delivery balance", amount(quote.expectedDeliveryBalanceBdt)]]}/>
      {!quote.accepted && <button className={styles.primary} type="button" disabled={busy} onClick={() => accept(quote)}>Accept quote #{quote.quoteVersionId}</button>}
    </article>)}
    {cursor && <button type="button" className={styles.secondary} disabled={busy} onClick={more}>Load more quotes</button>}
  </section>;
}

function BuyerOrders() {
  const [items, setItems] = useState<Order[]>([]);
  const [cursor, setCursor] = useState<string | null>(null);
  const [detail, setDetail] = useState<Detail | null>(null);
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState("");
  const [refresh, setRefresh] = useState(0);
  useEffect(() => {
    let active = true;
    setBusy(true); setError(""); setDetail(null); setItems([]); setCursor(null);
    apiRequest<Page<Order>>("/api/v1/orders").then(({ data }) => {
      if (active) { setItems(data.items); setCursor(data.nextCursor); }
    }).catch(cause => { if (active) setError(message(cause)); })
      .finally(() => { if (active) setBusy(false); });
    return () => { active = false; };
  }, [refresh]);

  async function open(id: string) {
    if (busy) return;
    setBusy(true); setError(""); setDetail(null);
    try { setDetail((await apiRequest<Detail>("/api/v1/orders/" + id)).data); }
    catch (cause) { setError(message(cause)); }
    finally { setBusy(false); }
  }
  async function more() {
    if (!cursor || busy) return;
    setBusy(true); setError("");
    try {
      const { data } = await apiRequest<Page<Order>>("/api/v1/orders?cursor=" + encodeURIComponent(cursor));
      setItems(prior => [...prior, ...data.items]); setCursor(data.nextCursor);
    } catch (cause) { setError(message(cause)); }
    finally { setBusy(false); }
  }

  return <section className={styles.section}>
    <div className={styles.heading}><h2>My orders</h2><button className={styles.secondary} type="button" disabled={busy} onClick={() => setRefresh(r => r + 1)}>Refresh</button></div>
    {error && <p role="alert" className={styles.error}>{error}</p>}
    {busy && <p role="status" className={styles.empty}>Loading order information…</p>}
    {!busy && !error && !items.length && <p className={styles.empty}>Your confirmed orders will appear here.</p>}
    {items.map(item => <button key={item.orderId} className={styles.order} type="button" disabled={busy} onClick={() => open(item.orderId)}>
      <span><strong>Order #{item.orderId}</strong><small>Request #{item.requestId} · {dhaka(item.confirmedAtUtc)} (Dhaka)</small></span>
      <span>{humanize(item.state)} ›</span>
    </button>)}
    {cursor && <button className={styles.secondary} type="button" disabled={busy} onClick={more}>Load more orders</button>}
    {detail && <article className={styles.card}>
      <div className={styles.heading}><div><h3>Order #{detail.orderId}</h3><p>{detail.destination} · {humanize(detail.state)}</p></div><button className={styles.secondary} type="button" onClick={() => setDetail(null)}>Close details</button></div>
      <p>Delivery from {dhaka(detail.deliveryStartUtc)} to {dhaka(detail.deliveryEndUtc)} (Dhaka)</p>
      <SourceLines lines={detail.lines}/>
      <h4>Settlement</h4>
      <Amounts items={[["Advance paid", amount(detail.settlement.advancesPaidBdt)], ["Balance due", detail.settlement.balanceDueBdt === null ? "Pending" : amount(detail.settlement.balanceDueBdt)], ["Refundable credit", amount(detail.settlement.refundableCreditBdt)], ["Receipt", detail.settlement.receiptIssued ? "Issued" : "Pending"]]}/>
      <h4>Milestones</h4>
      <ul className={styles.milestones}>{detail.milestones.map((m, i) => <li key={i}><strong>{humanize(m.kind)}</strong> · Line #{m.orderLineId} · {dhaka(m.atUtc)} (Dhaka)</li>)}</ul>
    </article>}
  </section>;
}

export default function BuyerWorkspace({ view }: { view?: View }) {
  const [selected, setSelected] = useState<View>("quotes");
  return <div className={styles.workspace}>
    {!view && <nav className={styles.tabs} aria-label="Buyer workspace">
      <button aria-pressed={selected === "quotes"} onClick={() => setSelected("quotes")}>My quotes</button>
      <button aria-pressed={selected === "orders"} onClick={() => setSelected("orders")}>My orders</button>
    </nav>}
    {(view || selected) === "quotes" ? <QuoteLookup/> : <BuyerOrders/>}
  </div>;
}
