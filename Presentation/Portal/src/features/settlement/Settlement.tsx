import { useState } from "react";
import { FileDown } from "lucide-react";
import { previewRole } from "@/lib/api";
import { Action, Amount, Field, Ledger, List, Read, Reload, Weight } from "../shared/Controls";
import {
  at,
  base,
  dateTime,
  decimal,
  grams,
  kg,
  local,
  money,
  required,
  text,
  useList,
  useRead,
  utc,
  version,
} from "../shared/data";

type Source = { orderLineId: string; farmLabel: string; netG: string; advanceDueBdt?: string };
type Order = {
  orderId: string;
  confirmedAtUtc: string;
  state: string;
  lines: Source[];
};
type Summary = {
  receiptId?: string;
  receiptIssued: boolean;
  advancesPaidBdt: string;
  balanceDueBdt: string | null;
  refundableCreditBdt: string;
  lines?: { orderLineId: string; dispatchedG?: string; advanceDueBdt?: string; advancePaidBdt?: string }[];
  payments?: {
    paymentId: string;
    kind: string;
    method: string;
    amount: string;
    reference: string;
    occurredAtUtc: string;
  }[];
};
type Issue = {
  disputeId: string;
  orderLineId: string;
  reason: string;
  status: string;
  decision?: string;
  etag?: string;
};
type Receipt = {
  receiptId: string;
  orderId: string;
  issuedAtUtc: string;
  invoiceTotal: string;
  dueAtIssue: string;
  creditAtIssue: string;
  lines: {
    orderLineId: string;
    farmLabel: string;
    dispatchedG: string;
    deliveredG: string;
    acceptedG: string;
    acceptedValue: string;
    freightShare: string;
    storageShare: string;
  }[];
};
function ChooseLine({ lines }: { lines: Source[] }) {
  return (
    <label>
      Order line
      <select name="line" required defaultValue="">
        <option value="">Select a line</option>
        {lines.map((l) => (
          <option key={l.orderLineId} value={l.orderLineId}>
            #{l.orderLineId} / {l.farmLabel} / {kg(l.netG)} kg
          </option>
        ))}
      </select>
    </label>
  );
}
function Payment({ order, done }: { order: Order; done: () => void }) {
  const [kind, setKind] = useState("Advance");
  return (
    <details>
      <summary>Record payment or refund</summary>
      <Action
        label="Record payment evidence"
        confirm="Save this payment to the order ledger?"
        done={done}
        run={(f) => {
          const amount = decimal(text(f, "amount")),
            occurredAtUtc = utc(text(f, "when"));
          if (amount === "0.00") throw new Error("Enter an amount above zero.");
          if (Date.parse(occurredAtUtc) > Date.now())
            throw new Error("Payment time cannot be in the future.");
          if (kind === "Advance" && Date.parse(occurredAtUtc) < at(order.confirmedAtUtc).getTime())
            throw new Error("An advance must be recorded after confirmation.");
          return {
            path: "/orders/" + order.orderId + "/payments",
            body: {
              kind,
              orderLineId: kind === "Advance" ? required(f, "line") : null,
              amount,
              occurredAtUtc,
              method: text(f, "method"),
              reference: required(f, "ref"),
            },
          };
        }}
      >
        <p>Use the reference from the cash voucher or transfer. This records an existing payment.</p>
        <div className="form-grid">
          <label>
            Payment type
            <select value={kind} onChange={(e) => setKind(e.target.value)}>
              <option>Advance</option>
              <option>Delivery</option>
              <option>Refund</option>
            </select>
          </label>
          {kind === "Advance" && <ChooseLine lines={order.lines} />}
          <label>
            Method
            <select name="method">
              <option>Cash</option>
              <option>Transfer</option>
            </select>
          </label>
          <Amount name="amount" label="Amount" />
          <Field name="ref" label="Payment reference" maxLength={100} />
          <Field
            name="when"
            type="datetime-local"
            label="Paid at (Dhaka)"
            max={local(new Date().toISOString())}
            step="1"
          />
        </div>
      </Action>
    </details>
  );
}
function Receiving({ order, summary, done }: { order: Order; summary: Summary; done: () => void }) {
  const lines = order.lines.map((l) => ({
    ...l,
    dispatched: summary.lines?.find((x) => x.orderLineId === l.orderLineId)?.dispatchedG,
  }));
  if (!lines.length || lines.some((l) => !l.dispatched)) return <p>Receiving opens after dispatch.</p>;
  return (
    <details>
      <summary>Record delivery and issue a receipt</summary>
      <Action
        label="Issue receipt"
        confirm="Issue the final receipt for all lines? You cannot edit it later."
        done={done}
        run={(f) => {
          const payload = lines.map(({ orderLineId, dispatched }) => {
            const deliveredG = grams(text(f, "delivered" + orderLineId), true),
              acceptedG = grams(text(f, "accepted" + orderLineId), true),
              discrepancyNote = text(f, "note" + orderLineId) || null;
            if (BigInt(deliveredG) > BigInt(dispatched!) || BigInt(acceptedG) > BigInt(deliveredG))
              throw new Error(
                "Check line #" +
                  orderLineId +
                  ". Accepted weight cannot exceed delivered weight or the dispatched amount.",
              );
            if (BigInt(acceptedG) !== BigInt(dispatched!) && !discrepancyNote)
              throw new Error("Explain the shortage or rejection for line #" + orderLineId + ".");
            return { orderLineId, deliveredG, acceptedG, discrepancyNote };
          });
          return { path: "/orders/" + order.orderId + "/receipts", body: { lines: payload } };
        }}
      >
        {lines.map((l) => (
          <div className="stack lined" key={l.orderLineId}>
            <strong>
              {l.farmLabel}, {kg(l.dispatched!)} kg dispatched
            </strong>
            <div className="form-grid">
              <Weight name={"delivered" + l.orderLineId} label="Delivered" />
              <Weight name={"accepted" + l.orderLineId} label="Accepted" />
            </div>
            <Field
              label="Reason for any shortage or rejection"
              name={"note" + l.orderLineId}
              required={false}
              maxLength={500}
            />
          </div>
        ))}
      </Action>
    </details>
  );
}
function ReceiptView({ path }: { path: string }) {
  const receipt = useRead<Receipt>(path);
  const preview = previewRole();
  return (
    <Read resource={receipt}>
      {(r) => (
        <div className="stack">
          <h3>Receipt issued {dateTime(r.issuedAtUtc)} (Dhaka)</h3>
          <Ledger
            headers={["Source", "Dispatched", "Delivered", "Accepted", "Produce", "Freight", "Storage"]}
            rows={r.lines.map((l) => ({
              id: l.orderLineId,
              cells: [
                l.farmLabel,
                kg(l.dispatchedG) + " kg",
                kg(l.deliveredG) + " kg",
                kg(l.acceptedG) + " kg",
                money(l.acceptedValue),
                money(l.freightShare),
                money(l.storageShare),
              ],
            }))}
          />
          <p>
            Invoice {money(r.invoiceTotal)}, due at issue {money(r.dueAtIssue)}, credit{" "}
            {money(r.creditAtIssue)}
          </p>
          <div className="actions">
            <a
              className="secondary"
              target="_blank"
              rel="noopener"
              href={preview ? `/demo/receipt-${r.receiptId}-order-${r.orderId}.html` : base + path + "/exports/html"}
            >
              Open receipt
            </a>
            <a
              className="secondary"
              download
              href={preview ? `/demo/receipt-${r.receiptId}-order-${r.orderId}.csv` : base + path + "/exports/csv"}
            >
              <FileDown size={18} /> Download CSV
            </a>
          </div>
        </div>
      )}
    </Read>
  );
}
function Disputes({ order, buyer, receiptId }: { order: Order; buyer: boolean; receiptId: string }) {
  const path = "/orders/" + order.orderId + "/disputes";
  const list = useList<Issue>(path);
  const [note, setNote] = useState("");
  function done() {
    setNote(buyer ? "Dispute submitted." : "Decision saved.");
    void list.load();
  }
  return (
    <div className="stack">
      <h3>Disputes</h3>
      {note && (
        <p role="status" className="notice">
          {note}
        </p>
      )}
      {buyer && (
        <details>
          <summary>Report a problem with a receipt line</summary>
          <Action
            label="Open dispute"
            run={(f) => ({
              path,
              body: { receiptId, orderLineId: required(f, "line"), reason: required(f, "reason") },
            })}
            done={done}
          >
            <ChooseLine lines={order.lines} />
            <Field label="Reason" name="reason" maxLength={500} />
          </Action>
        </details>
      )}
      <List resource={list} empty="No disputes recorded.">
        {(rows) =>
          rows.map((r) => (
            <article key={r.disputeId} className="lined">
              <strong>
                Line #{r.orderLineId} / {r.status}
              </strong>
              <p>{r.reason}</p>
              {r.decision && <p>{r.decision}</p>}
              {!buyer && r.status === "Open" && (
                <Action
                  label="Save decision"
                  run={(f) => ({
                    path: path + "/" + r.disputeId + "/resolve",
                    etag: version(r.etag),
                    body: { decision: required(f, "decision") },
                  })}
                  done={done}
                >
                  <Field name="decision" label="Decision" maxLength={500} />
                </Action>
              )}
            </article>
          ))
        }
      </List>
    </div>
  );
}
function Balance({ order, buyer, onChanged }: { order: Order; buyer: boolean; onChanged: () => void }) {
  const summary = useRead<Summary>("/orders/" + order.orderId + "/settlement");
  const [note, setNote] = useState("");
  const [revision, setRevision] = useState(0);
  function done() {
    setRevision((n) => n + 1);
    setNote(buyer ? "Receipt issued." : "Payment evidence saved.");
    void summary.load();
    onChanged();
  }
  return (
    <div className="stack">
      <div className="actions">
        <h3>Payment ledger</h3>
        <Reload resource={summary} />
      </div>
      {note && (
        <p role="status" className="notice">
          {note}
        </p>
      )}
      <Read resource={summary}>
        {(s) => (
          <div className="stack" key={revision}>
            <dl className="balances">
              {[
                ["Advances", s.advancesPaidBdt],
                ["Balance due", s.balanceDueBdt],
                ["Refundable credit", s.refundableCreditBdt],
              ].map(([k, v]) => (
                <div key={k}>
                  <dt>{k}</dt>
                  <dd>{v == null ? "Pending" : money(v)}</dd>
                </div>
              ))}
            </dl>
            {s.lines?.length && (
              <Ledger
                headers={["Source", "Advance due", "Recorded"]}
                rows={s.lines.map((l) => {
                  const source = order.lines.find((x) => x.orderLineId === l.orderLineId),
                    advance = l.advanceDueBdt ?? source?.advanceDueBdt;
                  return {
                    id: l.orderLineId,
                    cells: [
                      source?.farmLabel ?? "#" + l.orderLineId,
                      advance ? money(advance) : "Unavailable",
                      l.advancePaidBdt ? money(l.advancePaidBdt) : "Unavailable",
                    ],
                  };
                })}
              />
            )}
            {!buyer && !!s.payments?.length && (
              <>
                <h4>Recorded payments</h4>
                <Ledger
                  headers={["Type", "Method", "Amount", "Reference", "Paid at (Dhaka)"]}
                  rows={s.payments.map((payment) => ({
                    id: payment.paymentId,
                    cells: [
                      payment.kind,
                      payment.method,
                      money(payment.amount),
                      payment.reference,
                      dateTime(payment.occurredAtUtc),
                    ],
                  }))}
                />
              </>
            )}
            {!buyer && <Payment order={order} done={done} />}
            {buyer && !s.receiptIssued && !s.receiptId && order.state !== "Cancelled" && (
              <Receiving order={order} summary={s} done={done} />
            )}
            {s.receiptId && (
              <>
                <ReceiptView path={"/orders/" + order.orderId + "/receipts/" + s.receiptId} />
                <Disputes order={order} buyer={buyer} receiptId={s.receiptId} />
              </>
            )}
          </div>
        )}
      </Read>
    </div>
  );
}
export function Settlement({
  order,
  buyer = false,
  onChanged,
}: {
  order: Order;
  buyer?: boolean;
  onChanged: () => void;
}) {
  const [open, setOpen] = useState(false);
  return (
    <div className="lined stack">
      <div>
        <button type="button" className="secondary" aria-expanded={open} onClick={() => setOpen(!open)}>
          {open ? "Close ledger" : buyer ? "Receiving and receipts" : "Payments and disputes"}
        </button>
      </div>
      {open && <Balance order={order} buyer={buyer} onChanged={onChanged} />}
    </div>
  );
}
