import { useState, type FormEvent } from "react";
import { Plus } from "lucide-react";
import { apiRequest, roles, type ParticipantRole } from "@/lib/api";
import { Field, Ledger, List, Panel, Problem, Reload } from "../shared/Controls";
import { base, errorText, required, useList } from "../shared/data";

const participantsPath = "/admin/participants";

type Participant = {
  id: number;
  displayName: string;
  email: string;
  role: Exclude<ParticipantRole, "Admin">;
  isActive: boolean;
};

function CoordinatorForm({ onCreated }: { onCreated: (account: Participant) => void }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    const fields = new FormData(event.currentTarget);
    setBusy(true);
    setError("");
    try {
      const { data } = await apiRequest<Participant>(base + participantsPath, {
        method: "POST",
        body: {
          displayName: required(fields, "displayName"),
          email: required(fields, "email"),
          password: String(fields.get("password") ?? ""),
        },
      });
      onCreated(data);
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="entry" onSubmit={submit}>
      <fieldset disabled={busy}>
        <div className="form-grid">
          <Field name="displayName" label="Display name" maxLength={120} />
          <Field name="email" label="Email address" type="email" maxLength={256} />
          <Field
            name="password"
            label="Initial password"
            type="password"
            autoComplete="new-password"
            minLength={6}
            maxLength={256}
            aria-describedby="coordinator-password-hint"
          />
          <p id="coordinator-password-hint" className="muted wide">
            Use at least six characters, with uppercase, lowercase, a number and a symbol.
          </p>
        </div>
        {error && <Problem message={error} />}
        <div>
          <button className="primary" type="submit">{busy ? "Creating…" : "Create coordinator"}</button>
        </div>
      </fieldset>
    </form>
  );
}

export default function Participants() {
  const list = useList<Participant>(participantsPath);
  const [creating, setCreating] = useState(false);
  const [changingId, setChangingId] = useState<number | null>(null);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const records = { ...list, loading: list.loading || changingId !== null };

  function created(account: Participant) {
    setCreating(false);
    setError("");
    setNotice(`Coordinator account created for ${account.email}.`);
    void list.load();
  }

  async function updateStatus(participant: Participant) {
    setChangingId(participant.id);
    setError("");
    setNotice("");
    try {
      const { data } = await apiRequest<Participant>(base + participantsPath + "/" + participant.id, {
        method: "PATCH",
        body: { isActive: !participant.isActive },
      });
      setNotice(data.displayName + (data.isActive ? " is now active." : " is now inactive."));
      await list.load();
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setChangingId(null);
    }
  }

  return (
    <>
      {creating && (
        <Panel title="New coordinator" onClose={() => setCreating(false)}>
          <CoordinatorForm onCreated={created} />
        </Panel>
      )}
      <Panel
        title="Participant accounts"
        tools={
          <>
            {!creating && (
              <button className="primary" type="button" onClick={() => setCreating(true)}>
                <Plus size={18} /> New coordinator
              </button>
            )}
            <Reload resource={records} />
          </>
        }
      >
        {notice && <p className="notice" role="status">{notice}</p>}
        {error && <Problem message={error} />}
        <List resource={records} empty="No participant accounts found.">
          {(participants) => (
            <Ledger
              headers={["Name", "Email", "Role", "Status", "Access"]}
              rows={participants.map((participant) => {
                const action = participant.isActive ? "Deactivate" : "Activate";
                return {
                  id: String(participant.id),
                  cells: [
                    participant.displayName,
                    participant.email,
                    roles[participant.role],
                    participant.isActive ? "Active" : "Inactive",
                    <button
                      key="access"
                      type="button"
                      className="link"
                      aria-label={action + " " + participant.displayName}
                      disabled={records.loading}
                      onClick={() => void updateStatus(participant)}
                    >
                      {changingId === participant.id ? "Saving…" : action}
                    </button>,
                  ],
                };
              })}
            />
          )}
        </List>
      </Panel>
    </>
  );
}
