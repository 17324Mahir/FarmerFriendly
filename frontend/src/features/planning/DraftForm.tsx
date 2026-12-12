import { useState } from "react";
import { apiRequest } from "@/lib/api";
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
  const [version, setVersion] = useState("");
  return <Section title="Claim an open request">
    <p className={s.hint}>Choose a request from the <a className={s.textButton} href="#requests">request queue</a> or enter its ID below.</p>
    <form onSubmit={e => { e.preventDefault(); void command.submit(async () => {
      const requestId = positiveId(id, "the request ID");
      const result = await command.run<{requestId: string}>(`${apiBase}/requests/${requestId}/claim`, {}, version.trim());
      onNotify(`Request #${result.requestId} is now assigned to you.`);
      setId(""); setVersion("");
    }); }}>
      <fieldset disabled={command.busy} className={s.form}>
        <div className={s.grid}>
          <IdField label="Request ID" value={id} onChange={e => { setId(e.target.value); setVersion(""); }} />
          <Field label="Request version (ETag)" required value={version} onChange={e => setVersion(e.target.value)} />
        </div>
        <div className={s.actions}><button className={s.primary}>Claim request</button>
          <button className={s.secondary} type="button" disabled={!id} onClick={() => void command.submit(async () => {
            const requestId = positiveId(id, "the request ID");
            const result = await apiRequest<unknown>(`${apiBase}/requests/${requestId}`);
            if (!result.etag) throw new Error("Enter the request version from the Marketplace work queue.");
            setVersion(result.etag);
          })}>Look up version</button>
        </div>
      </fieldset>
    </form>
  </Section>;
}
