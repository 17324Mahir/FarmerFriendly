"use client";

import { useEffect, useRef, useState } from "react";
import { apiRequest, ApiError } from "@/lib/api";
import { dateTime } from "../shared/data";
import { ClaimForm, DraftForm } from "./DraftForm";
import { Notice, Section } from "./Fields";
import { LifecycleForm } from "./LifecycleForm";
import { apiBase, message, pageState, positiveId, usePlanCommand, type Plan } from "./planning";
import { QuoteReview } from "./QuoteReview";
import { QuoteRoundForm } from "./QuoteRoundForm";
import s from "./planning.module.css";

type Props = { planId: string | null; onPlanChange: (id: string | null) => void; onNotify: (text: string) => void };
type Panel = "overview" | "edit" | "quote" | "cancel" | "resolve";

function NewPlan({ onPlanChange, onNotify }: Omit<Props, "planId">) {
  const command = usePlanCommand();
  return <div className={s.workspace}>
    {command.error && <Notice>{command.error}</Notice>}
    <DraftForm command={command} saved={id => { onNotify(`Draft #${id} created.`); onPlanChange(id); }} />
    <ClaimForm command={command} onNotify={onNotify} />
  </div>;
}

function PlanDetail({ planId, onNotify }: { planId: string; onNotify: Props["onNotify"] }) {
  const [plan, setPlan] = useState<Plan | null>(null);
  const [etag, setEtag] = useState<string | null>(null);
  const [reload, setReload] = useState(0);
  const pendingRead = useRef<{ path: string; reload: number; result: ReturnType<typeof apiRequest<Plan>> } | null>(null);
  const [loading, setLoading] = useState(true);
  const [last, setLast] = useState("");
  const [error, setError] = useState("");
  const [panel, setPanel] = useState<Panel>("overview");
  const [confirming, setConfirming] = useState(false);
  const [orderIds, setOrderIds] = useState<string[]>([]);
  const command = usePlanCommand();
  const refresh = () => { setLoading(true); setReload(n => n + 1); };
  function done(text: string) {
    onNotify(text); setPanel("overview"); setConfirming(false); refresh();
  }
  useEffect(() => {
    let active = true;
    async function read() {
      try {
        const id = positiveId(planId, "the plan ID");
        const path = `${apiBase}/plans/${id}`;
        if (pendingRead.current?.path !== path || pendingRead.current.reload !== reload)
          pendingRead.current = { path, reload, result: apiRequest<Plan>(path) };
        const result = await pendingRead.current.result;
        if (!active) return;
        setPlan(result.data); setEtag(result.etag); setLast(dateTime(new Date().toISOString()));
        setError(result.etag ? "" : "The plan version is missing. Refresh before making changes.");
      } catch (failure) {
        if (active) {
          setError(message(failure));
          if (failure instanceof ApiError && [401, 403, 404].includes(failure.status)) {
            setPlan(null); setEtag(null);
          }
        }
      }
      finally { if (active) setLoading(false); }
    }
    void read();
    return () => { active = false; };
  }, [planId, reload]);

  if (!plan) return <div className={s.workspace}>{error
    ? <Notice>{error} <button className={s.textButton} disabled={loading} onClick={refresh}>Retry</button></Notice>
    : <p role="status" className={s.card}>Loading plan…</p>}</div>;
  const editable = plan.state === "Draft" || plan.state === "Quoted";
  const canCancel = ["Draft", "Quoted", "Confirmed", "CancelPending"].includes(plan.state);
  const canResolve = ["Confirmed", "Completed", "CancelPending"].includes(plan.state);
  const accepted = plan.requests.filter(r => r.accepted).length;
  const ready = plan.state === "Quoted" && accepted > 0 && accepted === plan.requests.length;
  const blocked = command.busy || loading || !etag || Boolean(error);
  const available: [Panel, string][] = [["overview", "Overview"]];
  if (editable) available.push(["edit", "Edit draft"], ["quote", "Prepare quotes"]);
  if (canCancel) available.push(["cancel", "Cancel plan"]);
  if (canResolve) available.push(["resolve", "Resolution"]);
  const visible = available.some(([key]) => key === panel) ? panel : "overview";
  const revision = [plan.tripId, plan.state, plan.round, ...plan.requests.map(r => r.requestId)].join("-");

  return <div className={s.workspace} aria-busy={command.busy || loading}>
    <section className={s.summary}>
      <div className={s.summaryTop}><div><h2>Trip #{plan.tripId}</h2><p>{plan.requests.length} active {plan.requests.length === 1 ? "request" : "requests"} / {plan.round ? "Quote round " + plan.round : "No quotes issued"}</p></div>
        <span className={s.status}>{pageState(plan.state)}</span></div>
      <div className={s.panelNav} aria-label="Plan actions">
        {available.map(([key, label]) => <button type="button" key={key} aria-pressed={key === visible} disabled={command.busy}
          className={key === visible ? s.navCurrent : s.navItem} onClick={() => { setPanel(key); setConfirming(false); command.clearError(); }}>{label}</button>)}
        <button type="button" className={s.refresh} disabled={command.busy || loading} onClick={refresh}>{loading ? "Refreshing…" : "Refresh"}</button>
      </div>
    </section>
    {error && <Notice>{error} Last updated {last} (Dhaka).</Notice>}
    {command.error && <Notice>{command.error}</Notice>}
    {visible === "overview" && <>
      <Section title="Buyer requests">
        {plan.requests.length ? <>
          {plan.state === "Quoted" && <p className={s.hint}>{accepted} of {plan.requests.length} buyers have accepted round {plan.round}.</p>}
          {plan.requests.map(r => <QuoteReview key={r.requestId + "-" + (r.quoteVersionId ?? "") + "-" + r.accepted} request={r} />)}
        </> : <p className={s.hint}>No active requests on this plan.</p>}
      </Section>
      {plan.state === "Quoted" && <Section title="Order confirmation">
        <p className={s.hint}>{ready ? "All buyers have accepted this quote round." : "Every buyer must accept their current quote before confirmation."}</p>
        {confirming && <p className={s.hint}>Confirming creates orders for {plan.requests.length} {plan.requests.length === 1 ? "buyer request" : "buyer requests"} and books the stock, transport and storage in this round.</p>}
        <div className={s.actions}>
          <button className={s.primary} disabled={!ready || blocked} onClick={() => {
            if (!confirming) { setConfirming(true); return; }
            void command.submit(async () => {
              const result = await command.run<{orders: {orderId: string}[]}>(`${apiBase}/plans/${planId}/confirm`, { round: plan.round }, etag!);
              setOrderIds(result.orders.map(o => o.orderId));
              done(`Plan #${plan.planId} confirmed.`);
            });
          }}>{confirming ? "Confirm and book" : "Confirm orders"}</button>
          {confirming && <button className={s.secondary} disabled={blocked} onClick={() => setConfirming(false)}>Go back</button>}
        </div>
      </Section>}
      {orderIds.length > 0 && <Section title="Confirmed orders"><p className={s.hint}>{orderIds.map(id => "#" + id).join(", ")}</p></Section>}
    </>}
    <div inert={blocked} key={revision}>
      {visible === "edit" && etag && <DraftForm plan={plan} etag={etag} command={command} saved={() => done(`Plan #${planId} updated.`)} />}
      {visible === "quote" && etag && <QuoteRoundForm plan={plan} etag={etag} command={command} issued={round => done(`Quote round ${round} issued.`)} />}
      {(visible === "cancel" || visible === "resolve") && etag && <LifecycleForm key={visible} mode={visible} plan={plan} etag={etag} command={command} done={done} />}
    </div>
  </div>;
}

export default function CoordinatorPlanning(props: Props) {
  return props.planId ? <PlanDetail key={props.planId} planId={props.planId} onNotify={props.onNotify} /> : <NewPlan {...props} />;
}
