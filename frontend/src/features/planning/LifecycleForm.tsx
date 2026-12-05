import { useState } from "react";
import { Field, IdField, Section } from "./Fields";
import { apiBase, positiveId, type Plan, type PlanCommand } from "./planning";
import s from "./planning.module.css";

export function LifecycleForm({ mode, plan, etag, command, done }: {
  mode: "cancel" | "resolve"; plan: Plan; etag: string; command: PlanCommand; done: (notice: string) => void;
}) {
  const [reason, setReason] = useState("");
  const [action, setAction] = useState("");
  const [line, setLine] = useState("");
  const [kind, setKind] = useState("");
  const cancel = mode === "cancel";
  const base = `${apiBase}/plans/${plan.planId}`;
  return <Section title={cancel ? "Cancel plan" : "Record a resolution"}>
    <form onSubmit={e => { e.preventDefault(); void command.submit(async () => {
      if (!reason.trim()) throw new Error("Enter a reason.");
      if (cancel) {
        const result = await command.run<{state: string; outstandingCustodyIds: string[]}>(`${base}/cancel`, { reason: reason.trim() }, etag);
        done(result.state === "CancelPending"
          ? `Cancellation pending physical release of order lines ${result.outstandingCustodyIds.join(", ")}.`
          : `Plan #${plan.planId} cancelled.`);
      } else {
        if (!action.trim()) throw new Error("Describe the action taken.");
        const body = { reason: reason.trim(), action: action.trim(), evidence: { orderLineId: positiveId(line, "the order line ID"), kind } };
        const result = await command.run<{eventId:string}>(`${base}/resolutions`, body, etag);
        done(`Resolution #${result.eventId} recorded.`);
      }
    }); }}>
      <fieldset className={s.form} disabled={command.busy}>
        {cancel && <p className={s.hint}>Unused reservations can be released. Goods already collected or stored require physical return or release.</p>}
        <label className={s.field}><span>Reason</span><textarea rows={2} required maxLength={500} value={reason} onChange={e => setReason(e.target.value)} /></label>
        {!cancel && <>
          <Field label="Action taken" required maxLength={240} value={action} onChange={e => setAction(e.target.value)} />
          <div className={s.grid}>
            <IdField label="Order line ID" value={line} onChange={e => setLine(e.target.value)} />
            <label className={s.field}><span>Recorded milestone</span><select required value={kind} onChange={e => setKind(e.target.value)}>
              <option value="">Select a milestone</option>
              {Object.entries({ Collected: "Collected", InStorage: "In storage", StorageReleased: "Storage released", Returned: "Returned", Dispatched: "Dispatched", Received: "Received" }).map(([value, label]) => <option value={value} key={value}>{label}</option>)}
            </select></label>
          </div>
        </>}
        <div><button className={cancel ? s.danger : s.primary}>{cancel ? "Confirm cancellation" : "Save resolution"}</button></div>
      </fieldset>
    </form>
  </Section>;
}
