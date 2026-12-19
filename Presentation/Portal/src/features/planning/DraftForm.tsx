import { useState } from "react";
import type { RequestSummary } from "../marketplace/Market";
import { Read } from "../shared/Controls";
import { dateTime, kg, useList, version } from "../shared/data";
import { Field, IdField, Section } from "./Fields";
import { apiBase, idList, positiveId, type Plan, type PlanCommand } from "./planning";
import s from "./planning.module.css";

export function DraftForm({ plan, etag, command, saved }: {
  plan?: Plan; etag?: string; command: PlanCommand; saved: (id: string) => void;
}) {
  const [trip, setTrip] = useState(plan?.tripId ?? "");
  const [requests, setRequests] = useState(plan?.requests.map(r => r.requestId).join(", ") ?? "");
  return <Section title={plan ? "Edit plan" : "Create a shipment plan"}>
    <form onSubmit={e => { e.preventDefault(); void command.submit(async () => {
      const body = { tripId: positiveId(trip, "the trip ID"), requestIds: idList(requests) };
      const path = plan ? `${apiBase}/plans/${plan.planId}` : `${apiBase}/plans`;
      const result = await command.run<{planId: string}>(path, body, etag, plan ? "PATCH" : "POST");
      saved(result.planId);
    }); }}>
      <fieldset className={s.form} disabled={command.busy}>
        <div className={s.grid}>
          <IdField label="Trip ID" value={trip} onChange={e => setTrip(e.target.value)} />
          <Field label="Claimed request IDs" required value={requests} onChange={e => setRequests(e.target.value)} placeholder="101, 102" />
        </div>
        {plan?.state === "Quoted" && <p className={s.hint}>Saving returns this plan to draft. Buyers must accept a new quote round.</p>}
        <div><button className={s.primary}>{plan ? "Save changes" : "Create draft"}</button></div>
      </fieldset>
    </form>
  </Section>;
}

export function ClaimForm({ command, onNotify }: { command: PlanCommand; onNotify: (text: string) => void }) {
  const [id, setId] = useState("");
  const queue = useList<RequestSummary>("/requests");
  const choices = queue.data?.items.filter(r => r.status === "Open" && r.assignedCoordinatorId == null) ?? [];
  const selected = choices.find(r => r.requestId === id);
  return <Section title="Claim an open request">
    <p className={s.hint}>After claiming, open the <a className={s.textButton} href="#requests">request queue</a> to review delivery and storage details.</p>
    <Read resource={queue}>{page => (
      <form onSubmit={e => { e.preventDefault(); void command.submit(async () => {
        if (!selected) return;
        const requestId = positiveId(selected.requestId, "the request ID");
        const result = await command.run<{requestId: string}>(`${apiBase}/requests/${requestId}/claim`, {}, version(selected.etag));
        onNotify(`Request #${result.requestId} is now assigned to you.`);
        setId("");
        await queue.load();
      }); }}>
        <fieldset disabled={command.busy || queue.loading} className={s.form}>
          {choices.length ? (
            <label className={s.field}>Unassigned request
              <select required value={selected?.requestId ?? ""} onChange={e => setId(e.target.value)}>
                <option value="">Choose a request</option>
                {choices.map(r => <option key={r.requestId} value={r.requestId}>
                  #{r.requestId} · {r.cropName || "Crop #" + r.cropId} · {kg(r.requestedG)} kg · {dateTime(r.deliveryStartUtc)} (Dhaka)
                </option>)}
              </select>
            </label>
          ) : <p className={s.hint}>{page.nextCursor ? "Load more to check the rest of the queue." : "No open requests are waiting for assignment."}</p>}
          <div className={s.actions}>
            {choices.length > 0 && <button className={s.primary} disabled={!selected}>Claim request</button>}
            {page.nextCursor && <button type="button" className={s.secondary} onClick={() => void queue.load(page.nextCursor!)}>Load more</button>}
            <button type="button" className={s.secondary} onClick={() => {
              setId(""); command.clearError(); void queue.load();
            }}>Refresh queue</button>
          </div>
        </fieldset>
      </form>
    )}</Read>
  </Section>;
}
