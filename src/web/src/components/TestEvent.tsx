import { useEffect, useRef, useState, type FormEvent } from "react";
import { api, errorsOf } from "../api";
import { eventTypeOf } from "../diagram";
import type { Workflow } from "../types";

interface Props {
  workflows: Workflow[];
  onClose: () => void;
  onSent: (id: string, executions: string[]) => void;
}

const sample = JSON.stringify({ userId: "42", email: "ana@example.com" }, null, 2);

export function TestEvent({ workflows, onClose, onSent }: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const types = [...new Set(workflows.filter(item => item.state === "Active").map(item => eventTypeOf(item.diagram)))];
  const [type, setType] = useState(types[0] ?? "");
  const [data, setData] = useState(sample);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);

  useEffect(() => dialog.current?.showModal(), []);

  async function send(event: FormEvent) {
    event.preventDefault();
    let parsed: unknown;
    try {
      parsed = JSON.parse(data);
    } catch {
      parsed = null;
    }
    if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) {
      setError("Write the data as a JSON object.");
      return;
    }
    setBusy(true);
    try {
      const receipt = await api.sendTestEvent(type.trim(), parsed);
      onSent(receipt.id, receipt.executions);
    } catch (failure) {
      setError(errorsOf(failure)[0]);
      setBusy(false);
    }
  }

  return (
    <dialog ref={dialog} className="dialog" aria-label="Send test event" onClose={onClose}>
      <form onSubmit={send}>
        <h2>Send test event</h2>
        {error && <p className="form-error" role="alert">{error}</p>}
        <label className="field">Event type
          <input value={type} required maxLength={200} list="event-types" onChange={event => setType(event.target.value)} />
        </label>
        <datalist id="event-types">{types.map(name => <option key={name} value={name} />)}</datalist>
        <label className="field">Data (JSON)
          <textarea rows={7} value={data} spellCheck={false} onChange={event => setData(event.target.value)} />
        </label>
        <footer>
          <button type="button" className="button" onClick={onClose}>Cancel</button>
          <button className="button primary" disabled={busy}>Send event</button>
        </footer>
      </form>
    </dialog>
  );
}
