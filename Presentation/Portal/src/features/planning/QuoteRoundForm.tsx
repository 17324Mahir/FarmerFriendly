import { useState } from "react";
import { apiRequest, newKey } from "@/lib/api";
import { Field, IdField, Section } from "./Fields";
import { apiBase, positiveId, type Plan, type PlanCommand, type Quote } from "./planning";
import s from "./planning.module.css";

type Day = { key: string; bayDayId: string; feeBdt: string };
type Line = { key: string; lotId: string; netG: string; grossG: string; crates: string; storageDays: Day[] };
type Member = { requestId: string; lines: Line[] };
const emptyLine = (): Line => ({ key: newKey(), lotId: "", netG: "", grossG: "", crates: "", storageDays: [] });

function prepare(member: Member) {
  const lines = member.lines.map(line => {
    const netG = positiveId(line.netG, "the net weight");
    const grossG = positiveId(line.grossG, "the gross weight");
    if (BigInt(grossG) < BigInt(netG)) throw new Error("Gross weight must include the net weight and packaging.");
    const crates = Number(positiveId(line.crates, "the crate count"));
    if (crates > 2147483647) throw new Error("The crate count exceeds the allowed range.");
    const storageDays = line.storageDays.map(day => {
      const match = /^(\d{1,17})(?:\.(\d{1,2}))?$/.exec(day.feeBdt.trim());
      if (!match) throw new Error("Enter a nonnegative BDT fee with up to two decimal places.");
      return { bayDayId: positiveId(day.bayDayId, "the storage day ID"), feeBdt: BigInt(match[1]).toString() + "." + (match[2] ?? "").padEnd(2, "0") };
    });
    if (new Set(storageDays.map(d => d.bayDayId)).size !== storageDays.length)
      throw new Error("A storage day can only appear once on a source line.");
    return { lotId: positiveId(line.lotId, "the source lot ID"), netG, grossG, crates, storageDays };
  });
  if (new Set(lines.map(l => l.lotId)).size !== lines.length) throw new Error(`Each source lot must appear once for request #${member.requestId}.`);
  return { requestId: member.requestId, lines };
}

function SourceLine({ line, change, remove }: { line: Line; change: (value: Line) => void; remove?: () => void }) {
  const updateDay = (day: Day) => change({ ...line, storageDays: line.storageDays.map(d => d.key === day.key ? day : d) });
  return <div className={s.source}>
    <div className={s.lineFields}>
      <IdField label="Source lot ID" value={line.lotId} onChange={e => change({ ...line, lotId: e.target.value })} />
      <IdField label="Net weight (g)" value={line.netG} onChange={e => change({ ...line, netG: e.target.value })} />
      <IdField label="Gross weight (g)" value={line.grossG} onChange={e => change({ ...line, grossG: e.target.value })} />
      <IdField label="Crates" value={line.crates} onChange={e => change({ ...line, crates: e.target.value })} />
    </div>
    {line.storageDays.map(day => <div className={s.day} key={day.key}>
      <IdField label="Bay-day ID" value={day.bayDayId} onChange={e => updateDay({ ...day, bayDayId: e.target.value })} />
      <Field label="Storage fee (BDT)" required inputMode="decimal" value={day.feeBdt} onChange={e => updateDay({ ...day, feeBdt: e.target.value })} />
      <button type="button" className={s.textButton} onClick={() => change({ ...line, storageDays: line.storageDays.filter(d => d.key !== day.key) })}>Remove day</button>
    </div>)}
    <div className={s.actions}>
      <button type="button" className={s.textButton} onClick={() => change({ ...line, storageDays: [...line.storageDays, { key: newKey(), bayDayId: "", feeBdt: "" }] })}>Add storage day</button>
      {remove && <button type="button" className={s.textButton} onClick={remove}>Remove source</button>}
    </div>
  </div>;
}

export function QuoteRoundForm({ plan, etag, command, issued }: {
  plan: Plan; etag: string; command: PlanCommand; issued: (round: number) => void;
}) {
  const [fare, setFare] = useState("");
  const [members, setMembers] = useState<Member[]>(() => plan.requests.map(r => ({ requestId: r.requestId, lines: [emptyLine()] })));
  const replace = (member: Member, lines: Line[]) => setMembers(current => current.map(m => m.requestId === member.requestId ? { ...m, lines } : m));
  const hasQuotes = plan.requests.length > 0 && plan.requests.every(r => r.quoteVersionId);
  async function copyRound() {
    const quotes = await Promise.all(plan.requests.map(async r =>
      (await apiRequest<Quote>(`${apiBase}/quote-versions/${r.quoteVersionId}`)).data));
    setFare(quotes[0].fareOfferId);
    setMembers(quotes.map(q => ({
      requestId: q.requestId,
      lines: q.lines.map(l => ({ key: newKey(), lotId: l.lotId, netG: l.netG, grossG: l.grossG, crates: String(l.crates),
        storageDays: l.storageDays.map(d => ({ key: newKey(), bayDayId: d.bayDayId, feeBdt: d.feeBdt })) }))
    })));
  }
  return <Section title={`Prepare quote round ${plan.round + 1}`}>
    <form onSubmit={e => { e.preventDefault(); void command.submit(async () => {
      const body = { fareOfferId: positiveId(fare, "the approved fare offer ID"), requests: members.map(prepare) };
      const result = await command.run<{round: number}>(`${apiBase}/plans/${plan.planId}/quote-rounds`, body, etag);
      issued(result.round);
    }); }}>
      <fieldset className={s.form} disabled={command.busy}>
        <div className={s.actions}>
          <IdField label="Approved fare offer ID" value={fare} onChange={e => setFare(e.target.value)} />
          {hasQuotes && <button type="button" className={s.secondary} onClick={() => void command.submit(copyRound)}>Copy current round</button>}
        </div>
        {members.map(member => <div key={member.requestId} className={s.member}>
          <h3>Request #{member.requestId}</h3>
          {member.lines.map(line => <SourceLine key={line.key} line={line}
            change={v => replace(member, member.lines.map(l => l.key === line.key ? v : l))}
            remove={member.lines.length > 1 ? () => replace(member, member.lines.filter(l => l.key !== line.key)) : undefined} />)}
          <button type="button" className={s.secondary} onClick={() => replace(member, [...member.lines, emptyLine()])}>Add source lot</button>
        </div>)}
        {hasQuotes && <p className={s.hint}>Issuing a replacement round requires fresh acceptance from every buyer.</p>}
        <div><button className={s.primary} disabled={!members.length}>Issue quote round</button></div>
      </fieldset>
    </form>
  </Section>;
}
