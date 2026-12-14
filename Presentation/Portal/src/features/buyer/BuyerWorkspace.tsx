"use client";

import { Fragment, useEffect, useRef, useState, type FormEvent } from "react";
import { apiRequest, newKey, ApiError, previewRole } from "../../lib/api";
import { Settlement } from "../settlement/Settlement";
import { ChevronRight } from "lucide-react";
import {
  dateTime as dhaka,
  errorText as message,
  kg,
  money as amount,
  useList,
  useRead,
  words as humanize,
} from "../shared/data";
import { List, Read } from "../shared/Controls";
import styles from "./buyer.module.css";

type View = "quotes" | "orders";
type Page<T> = { items: T[]; nextCursor: string | null };
type Source = {
  quoteLineId: string;
  lotId: string;
  farmLabel: string;
  pickupPoint: string;
  netG: string;
  grossG: string;
  crates: number;
  termCode: string;
  produceAdvancePct: string | null;
  pricePerKgBdt: string;
  produceValueBdt: string;
  freightShareBdt: string;
  storageFeeBdt: string;
  advanceDueBdt: string;
  storageDays: { bayDayId: string; date: string; bayId: string; feeBdt: string }[];
};
type Quote = {
  quoteVersionId: string;
  requestId: string;
  round: number;
  destination: string;
  deliveryStartUtc: string;
  deliveryEndUtc: string;
  accepted: boolean;
  lines: Source[];
  produceValueBdt: string;
  freightShareBdt: string;
  storageFeeBdt: string;
  dueNowBdt: string;
  totalBdt: string;
  expectedDeliveryBalanceBdt: string;
};
type Order = { orderId: string; planId: string; requestId: string; state: string; confirmedAtUtc: string };
type Detail = Order & {
  destination: string;
  deliveryStartUtc: string;
  deliveryEndUtc: string;
  lines: (Source & { orderLineId: string })[];
  milestones: { orderLineId: string; kind: string; atUtc: string }[];
  settlement: {
    receiptIssued: boolean;
    advancesPaidBdt: string;
    balanceDueBdt: string | null;
    refundableCreditBdt: string;
  };
};

function Amounts({ items }: { items: [string, string][] }) {
  return (
    <dl className={styles.amounts}>
      {items.map(([label, value]) => (
        <Fragment key={label}>
          <dt>{label}</dt>
          <dd>{value}</dd>
        </Fragment>
      ))}
    </dl>
  );
}

function SourceLines({ lines }: { lines: Source[] }) {
  return (
    <div className={styles.sources}>
      {lines.map((line) => (
        <div className={styles.source} key={line.quoteLineId}>
          <div>
            <strong>{line.farmLabel}</strong> <span>· Lot #{line.lotId}</span>
          </div>
          <p>
            {kg(line.netG)} kg net / {kg(line.grossG)} kg gross / {line.crates} crates /{" "}
            {amount(line.pricePerKgBdt)}/kg
          </p>
          <p>
            {line.pickupPoint} / {humanize(line.termCode)}
            {line.produceAdvancePct ? " (" + line.produceAdvancePct + "%)" : ""}
          </p>
          <Amounts
            items={[
              ["Produce", amount(line.produceValueBdt)],
              ["Freight", amount(line.freightShareBdt)],
              ["Storage", amount(line.storageFeeBdt)],
              ["Advance", amount(line.advanceDueBdt)],
            ]}
          />
          {line.storageDays.map((day) => (
            <p key={day.bayDayId}>
              Storage bay #{day.bayId} / {day.date} / {amount(day.feeBdt)}
            </p>
          ))}
        </div>
      ))}
    </div>
  );
}

function QuoteLookup({ initial }: { initial?: string }) {
  const [lookup, setLookup] = useState<"request" | "quote">("request");
  const [input, setInput] = useState(initial ?? "");
  const [requestId, setRequestId] = useState("");
  const [items, setItems] = useState<Quote[]>([]);
  const [cursor, setCursor] = useState<string | null>(null);
  const [searched, setSearched] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const keys = useRef(new Map<string, string>());
  const [expired, setExpired] = useState<string[]>([]);
  const form = useRef<HTMLFormElement>(null);
  useEffect(() => {
    if (initial) form.current?.requestSubmit();
  }, [initial]);

  async function find(event: FormEvent) {
    event.preventDefault();
    if (busy) return;
    setBusy(true);
    setError("");
    setItems([]);
    setCursor(null);
    setSearched(false);
    try {
      const id = input.trim();
      if (lookup === "quote") {
        const result = await apiRequest<Quote>("/api/v1/quote-versions/" + id);
        // A direct link can point to a superseded round. The history API orders by increasing ID.
        if (!result.data.accepted) {
          let cursor: string | null = null;
          let latest: string | undefined;
          do {
            const suffix: string = cursor ? "?cursor=" + encodeURIComponent(cursor) : "";
            const response: { data: Page<Quote> } = await apiRequest<Page<Quote>>(
              "/api/v1/requests/" + result.data.requestId + "/quotes" + suffix,
            );
            latest = response.data.items.at(-1)?.quoteVersionId ?? latest;
            cursor = response.data.nextCursor;
          } while (cursor);
          if (latest !== id) setExpired((previous) => [...previous, id]);
        }
        setItems([result.data]);
      } else {
        const result = await apiRequest<Page<Quote>>("/api/v1/requests/" + id + "/quotes");
        setItems(result.data.items);
        setCursor(result.data.nextCursor);
        setRequestId(id);
      }
      setSearched(true);
    } catch (cause) {
      setError(message(cause));
    } finally {
      setBusy(false);
    }
  }

  async function more() {
    if (!cursor || busy) return;
    setBusy(true);
    setError("");
    try {
      const { data } = await apiRequest<Page<Quote>>(
        "/api/v1/requests/" + requestId + "/quotes?cursor=" + encodeURIComponent(cursor),
      );
      setItems((prior) => [...prior, ...data.items]);
      setCursor(data.nextCursor);
    } catch (cause) {
      setError(message(cause));
    } finally {
      setBusy(false);
    }
  }

  async function accept(quote: Quote) {
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      const id = quote.quoteVersionId;
      const key = keys.current.get(id) || newKey();
      keys.current.set(id, key);
      await apiRequest("/api/v1/quote-versions/" + id + "/accept", { method: "POST", body: {}, key });
      setItems((prior) =>
        prior.map((item) => (item.quoteVersionId === id ? { ...item, accepted: true } : item)),
      );
    } catch (cause) {
      if (cause instanceof ApiError && cause.code === "quote_superseded")
        setExpired((previous) => [...previous, quote.quoteVersionId]);
      setError(message(cause));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className={styles.section}>
      <h2>My quotes</h2>
      <form ref={form} onSubmit={find} className={styles.lookup}>
        <label>
          Find by
          <select value={lookup} onChange={e => setLookup(e.target.value as typeof lookup)}>
            <option value="request">Request ID</option>
            <option value="quote">Quote version ID</option>
          </select>
        </label>
        <label>
          {lookup === "request" ? "Request ID" : "Quote version ID"}
          <input
            type="text"
            inputMode="numeric"
            pattern="[1-9][0-9]*"
            maxLength={19}
            required
            value={input}
            onChange={e => setInput(e.target.value)}
          />
        </label>
        <button type="submit" className={styles.primary} disabled={busy}>
          Find quotes
        </button>
      </form>
      {error && (
        <p role="alert" className={styles.error}>
          {error}
        </p>
      )}
      {searched && !items.length && <p className={styles.empty}>This request has no quotes yet.</p>}
      {items.map((quote) => (
        <article className={styles.card} key={quote.quoteVersionId}>
          <div className={styles.heading}>
            <div>
              <h3>Quote #{quote.quoteVersionId}</h3>
              <p>
                Request #{quote.requestId} / Round {quote.round}
              </p>
            </div>
            <span className={styles.status}>
              {cursor || items.at(-1) !== quote || expired.includes(quote.quoteVersionId)
                ? "Previous version"
                : quote.accepted
                  ? "Accepted"
                  : "Awaiting consent"}
            </span>
          </div>
          <p>
            <strong>{quote.destination}</strong> / {dhaka(quote.deliveryStartUtc)} to{" "}
            {dhaka(quote.deliveryEndUtc)} (Dhaka)
          </p>
          <SourceLines lines={quote.lines} />
          <Amounts
            items={[
              ["Produce", amount(quote.produceValueBdt)],
              ["Freight", amount(quote.freightShareBdt)],
              ["Storage", amount(quote.storageFeeBdt)],
              ["Total", amount(quote.totalBdt)],
              ["Due now", amount(quote.dueNowBdt)],
              ["Expected delivery balance", amount(quote.expectedDeliveryBalanceBdt)],
            ]}
          />
          {!quote.accepted &&
            !cursor &&
            items.at(-1) === quote &&
            !expired.includes(quote.quoteVersionId) && (
              <div>
                <button
                  className={styles.primary}
                  type="button"
                  disabled={busy}
                  onClick={() => accept(quote)}
                >
                  Accept quote #{quote.quoteVersionId}
                </button>
              </div>
            )}
        </article>
      ))}
      {cursor && (
        <button type="button" className={styles.secondary} disabled={busy} onClick={more}>
          Load more quotes
        </button>
      )}
    </section>
  );
}

function BuyerOrders({ initialOrderId }: { initialOrderId?: string }) {
  const orders = useList<Order>("/orders");
  const [orderId, open] = useState<string | null>(initialOrderId ?? null);
  const selected = useRead<Detail>(orderId ? "/orders/" + orderId : null);

  function refresh() {
    void orders.load();
    if (orderId) void selected.load();
  }

  return (
    <section className={styles.section}>
      <div className={styles.heading}>
        <h2>My orders</h2>
        <button
          className={styles.secondary}
          type="button"
          disabled={orders.loading || selected.loading}
          onClick={refresh}
        >
          Refresh
        </button>
      </div>
      <List resource={orders} empty="No orders yet.">
        {items => items.map((item) => (
          <button
            key={item.orderId}
            className={styles.order}
            type="button"
            aria-expanded={orderId === item.orderId}
            onClick={() => open(orderId === item.orderId ? null : item.orderId)}
          >
            <span>
              <strong>Order #{item.orderId}</strong>
              <small>
                Request #{item.requestId} / {dhaka(item.confirmedAtUtc)} (Dhaka)
              </small>
            </span>
            <span className="actions">
              {humanize(item.state)} <ChevronRight size={18} />
            </span>
          </button>
        ))}
      </List>
      <Read resource={selected}>
        {detail => (
          <article className={styles.card} key={detail.orderId}>
            <div className={styles.heading}>
              <div>
                <h3>Order #{detail.orderId}</h3>
                <p>
                  {detail.destination} / {humanize(detail.state)}
                </p>
              </div>
              <button className={styles.secondary} type="button" onClick={() => open(null)}>
                Close details
              </button>
            </div>
            <p>
              Delivery from {dhaka(detail.deliveryStartUtc)} to {dhaka(detail.deliveryEndUtc)} (Dhaka)
            </p>
            <SourceLines lines={detail.lines} />
            <h4>Settlement</h4>
            <Amounts
              items={[
                ["Advance paid", amount(detail.settlement.advancesPaidBdt)],
                [
                  "Balance due",
                  detail.settlement.balanceDueBdt === null
                    ? "Pending"
                    : amount(detail.settlement.balanceDueBdt),
                ],
                ["Refundable credit", amount(detail.settlement.refundableCreditBdt)],
                ["Receipt", detail.settlement.receiptIssued ? "Issued" : "Pending"],
              ]}
            />
            <h4>Milestones</h4>
            <ul className={styles.milestones}>
              {detail.milestones.map((m, i) => (
                <li key={i}>
                  <strong>{humanize(m.kind)}</strong> / Line #{m.orderLineId} / {dhaka(m.atUtc)} (Dhaka)
                </li>
              ))}
            </ul>
            <Settlement order={detail} buyer onChanged={() => void selected.load()} />
          </article>
        )}
      </Read>
    </section>
  );
}

export default function BuyerWorkspace({
  view,
  requestId,
  orderId,
}: {
  view?: View;
  requestId?: string;
  orderId?: string;
}) {
  const [selected, setSelected] = useState<View>("quotes");
  return (
    <div className={styles.workspace}>
      {!view && (
        <nav className={styles.tabs} aria-label="Buyer workspace">
          <button aria-pressed={selected === "quotes"} onClick={() => setSelected("quotes")}>
            My quotes
          </button>
          <button aria-pressed={selected === "orders"} onClick={() => setSelected("orders")}>
            My orders
          </button>
        </nav>
      )}
      {(view || selected) === "quotes" ? (
        <QuoteLookup initial={requestId ?? (previewRole() ? "101" : undefined)} />
      ) : (
        <BuyerOrders key={orderId} initialOrderId={orderId} />
      )}
    </div>
  );
}
