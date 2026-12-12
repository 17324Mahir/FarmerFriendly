import { useRef, useState, type ReactNode, type InputHTMLAttributes, type FormEvent } from "react";
import { RefreshCw, X } from "lucide-react";
import { apiRequest, newKey, type RequestOptions } from "@/lib/api";
import { base, errorText, type Page } from "./data";

type Resource<T> = {
  data: T | null;
  error: string;
  loading: boolean;
  last: string;
  load: (cursor?: string) => Promise<void>;
};
export function Busy({ label = "Loading records…" }: { label?: string }) {
  return (
    <div className="busy" role="status">
      {label}
      <span />
      <span />
    </div>
  );
}
export function Problem({ message, retry, last }: { message: string; retry?: () => void; last?: string }) {
  return (
    <div className="problem" role="alert">
      <span>
        {message}
        {last && " Showing records last updated " + last + " (Dhaka)."}
      </span>
      {retry && (
        <button className="link" onClick={retry} type="button">
          Retry
        </button>
      )}
    </div>
  );
}
export function Read<T>({
  resource: r,
  children,
}: {
  resource: Resource<T>;
  children: (data: T) => ReactNode;
}) {
  return (
    <>
      {r.loading && !r.data && <Busy />}
      {r.error && (
        <Problem message={r.error} retry={() => void r.load()} last={r.data ? r.last : undefined} />
      )}
      {r.data && children(r.data)}
    </>
  );
}
export function List<T>({
  resource: r,
  children,
  empty,
}: {
  resource: Resource<Page<T>>;
  children: (items: T[]) => ReactNode;
  empty: ReactNode;
}) {
  return (
    <Read resource={r}>
      {(page) => (
        <>
          {page.items?.length ? children(page.items) : <div className="empty">{empty}</div>}
          {page.nextCursor && (
            <button
              className="secondary"
              disabled={r.loading}
              onClick={() => void r.load(page.nextCursor!)}
            >
              {r.loading ? "Loading…" : "Load more"}
            </button>
          )}
        </>
      )}
    </Read>
  );
}
export function Reload({ resource: r }: { resource: Pick<Resource<unknown>, "loading" | "load"> }) {
  return (
    <button
      type="button"
      className="row-go"
      disabled={r.loading}
      aria-label="Refresh records"
      title="Refresh records"
      onClick={() => void r.load()}
    >
      <RefreshCw size={18} />
    </button>
  );
}
export function Panel({
  title,
  tools,
  children,
  onClose,
}: {
  title: string;
  tools?: ReactNode;
  children: ReactNode;
  onClose?: () => void;
}) {
  return (
    <section className="panel">
      <div className="panel-head">
        <h2>{title}</h2>
        <div className="actions">
          {tools}
          {onClose && (
            <button type="button" className="row-go" aria-label="Close panel" onClick={onClose}>
              <X size={18} />
            </button>
          )}
        </div>
      </div>
      {children}
    </section>
  );
}
export function Field({
  label,
  name,
  required = true,
  ...props
}: InputHTMLAttributes<HTMLInputElement> & { label: string; name: string }) {
  return (
    <label>
      {label}
      <input name={name} required={required} {...props} />
    </label>
  );
}
export function Id({ label, name, ...props }: Parameters<typeof Field>[0]) {
  return (
    <Field label={label} name={name} inputMode="numeric" pattern="[1-9][0-9]*" maxLength={19} {...props} />
  );
}
export function Weight({ label, name, ...props }: Parameters<typeof Field>[0]) {
  return (
    <Field
      label={label + " (kg)"}
      name={name}
      inputMode="decimal"
      pattern="[0-9]+([.][0-9]{1,3})?"
      {...props}
    />
  );
}
export function Amount({ label, name, ...props }: Parameters<typeof Field>[0]) {
  return (
    <Field
      label={label + " (BDT)"}
      name={name}
      inputMode="decimal"
      pattern="[0-9]+([.][0-9]{1,2})?"
      {...props}
    />
  );
}
export type Command = { path: string } & RequestOptions;
type ActionProps<T> = {
  children?: ReactNode;
  label: string;
  run: (f: FormData) => Command;
  done: (result: T) => void;
  danger?: boolean;
  confirm?: string;
};
export function Action<T = unknown>({ children, label, run, done, danger, confirm }: ActionProps<T>) {
  const [busy, setBusy] = useState(false),
    [error, setError] = useState("");
  const key = useRef<{ input: string; value: string } | null>(null);
  const active = useRef(false);
  async function send(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (active.current) return;
    const form = event.currentTarget;
    try {
      setError("");
      const { path, ...request } = run(new FormData(form));
      if (confirm && !window.confirm(confirm)) return;
      const input = JSON.stringify([path, request.method, request.body]);
      if (key.current?.input !== input) key.current = { input, value: newKey() };
      active.current = true;
      setBusy(true);
      const response = await apiRequest<T>(base + path, {
        method: "POST",
        ...request,
        key: key.current.value,
      });
      key.current = null;
      done(response.data);
    } catch (e) {
      setError(errorText(e));
    } finally {
      setBusy(false);
      active.current = false;
    }
  }
  return (
    <form onSubmit={send} className="entry">
      <fieldset disabled={busy}>
        {children}
        {error && <Problem message={error} />}
        <div>
          <button className={danger ? "danger" : "primary"} type="submit" disabled={busy}>
            {busy ? "Saving…" : label}
          </button>
        </div>
      </fieldset>
    </form>
  );
}
export function Ledger({
  headers,
  rows,
}: {
  headers: string[];
  rows: { id: string; cells: ReactNode[] }[];
}) {
  return (
    <div className="table-wrap">
      <table>
        <thead>
          <tr>
            {headers.map((h) => (
              <th key={h} scope="col">
                {h}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map(({ id, cells }) => (
            <tr key={id}>
              {cells.map((cell, i) => (
                <td key={headers[i]} data-label={headers[i]}>
                  {cell}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
