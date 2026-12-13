import { useEffect, useState } from "react";
import { apiRequest } from "@/lib/api";
import { Notice } from "./Fields";
import { amount, apiBase, message, type Plan, type Quote } from "./planning";
import s from "./planning.module.css";

function QuoteDetails({ quote }: { quote: Quote }) {
  const terms: Record<string, string> = {
    CashOnDelivery: "Cash on delivery", FreightOnlyAdvance: "Freight paid in advance", ProduceAdvance: "Produce advance"
  };
  return <div className={s.review}>
    <div className={s.reviewHeading}><strong>Quote #{quote.quoteVersionId}</strong>
      <span>Buyer #{quote.buyerId} / {quote.destination}</span></div>
    {quote.lines.map(l => <div key={l.quoteLineId} className={s.reviewLine}>
      <strong>{l.farmLabel} / Lot #{l.lotId}</strong>
      <span>{l.netG} g net / {l.grossG} g gross / {l.crates} crates</span>
      <span>৳{amount(l.pricePerKgBdt)}/kg / {terms[l.termCode] ?? l.termCode}{l.produceAdvancePct && ` (${l.produceAdvancePct}%)`}</span>
      <span>Produce ৳{amount(l.produceValueBdt)} / Freight ৳{amount(l.freightShareBdt)} / Advance ৳{amount(l.advanceDueBdt)}</span>
      {l.storageDays.map(day => <span key={day.bayDayId}>Storage / {day.date} / ৳{amount(day.feeBdt)}</span>)}
    </div>)}
    <dl className={s.totals}>
      {Object.entries({ Produce: quote.produceValueBdt, Freight: quote.freightShareBdt, Storage: quote.storageFeeBdt, Total: quote.totalBdt, "Due now": quote.dueNowBdt, "Expected on delivery": quote.expectedDeliveryBalanceBdt }).map(([label, value]) =>
        <div key={label}><dt>{label}</dt><dd>৳{amount(value)}</dd></div>)}
    </dl>
  </div>;
}

type HistoryPage = { items: Quote[]; nextCursor: string | null };
export function QuoteReview({ request }: { request: Plan["requests"][number] }) {
  const [mode, setMode] = useState<"current" | "history" | null>(null);
  const [current, setCurrent] = useState<Quote | null>(null);
  const [history, setHistory] = useState<Quote[]>([]);
  const [cursor, setCursor] = useState<string | null>(null);
  const [nextPage, setNextPage] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    if (!mode) return;
    let active = true;
    async function read() {
      setBusy(true); setError("");
      try {
        if (mode === "current") {
          const { data } = await apiRequest<Quote>(`${apiBase}/quote-versions/${request.quoteVersionId}`);
          if (active) setCurrent(data);
        } else {
          const query = nextPage ? `?cursor=${encodeURIComponent(nextPage)}` : "";
          const { data } = await apiRequest<HistoryPage>(`${apiBase}/requests/${request.requestId}/quotes${query}`);
          if (active) {
            setHistory(old => nextPage ? [...old.filter(q => !data.items.some(item => item.quoteVersionId === q.quoteVersionId)), ...data.items] : data.items);
            setCursor(data.nextCursor);
          }
        }
      } catch (failure) { if (active) setError(message(failure)); }
      finally { if (active) setBusy(false); }
    }
    void read();
    return () => { active = false; };
  }, [mode, request.requestId, request.quoteVersionId, nextPage, attempt]);

  function toggle(view: "current" | "history") {
    setNextPage(""); setHistory([]); setCurrent(null); setCursor(null); setError("");
    setMode(old => old === view ? null : view);
  }
  return <div className={s.request}>
    <div className={s.requestHead}><strong>Request #{request.requestId}</strong>
      <span className={s.status}>{request.accepted ? "Accepted" : request.quoteVersionId ? "Awaiting buyer" : "Draft"}</span></div>
    <div className={s.actions}>
      {request.quoteVersionId && <button type="button" aria-expanded={mode === "current"} className={s.textButton} onClick={() => toggle("current")}>{mode === "current" ? "Hide quote" : "View quote"}</button>}
      <button type="button" aria-expanded={mode === "history"} className={s.textButton} onClick={() => toggle("history")}>{mode === "history" ? "Hide history" : "Quote history"}</button>
    </div>
    {mode && busy && <p role="status" className={s.hint}>Loading quotes…</p>}
    {mode && error && <Notice>{error} <button className={s.textButton} onClick={() => setAttempt(n => n + 1)}>Retry</button></Notice>}
    {mode === "current" && current && <QuoteDetails quote={current} />}
    {mode === "history" && <>
      {!busy && !error && !history.length && <p className={s.hint}>No quotes issued for this request.</p>}
      {history.map(q => <details className={s.history} key={q.quoteVersionId}><summary>Plan #{q.planId} / Round {q.round} / {q.accepted ? "Accepted" : "Issued"}</summary><QuoteDetails quote={q} /></details>)}
      {cursor && <button className={s.secondary} type="button" disabled={busy} onClick={() => setNextPage(cursor)}>More versions</button>}
    </>}
  </div>;
}
