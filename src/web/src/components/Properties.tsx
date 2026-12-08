import { useState } from "react";
import { operations, operators, splitDuration, text, units, type FlowNode, type Unit } from "../diagram";
import type { Parameters } from "../types";
import { Station } from "./Icons";

interface FieldProps {
  label: string;
  value: string;
  onChange: (value: string) => void;
  hint?: string;
  long?: boolean;
  number?: boolean;
}

function Field({ label, value, onChange, hint, long, number }: FieldProps) {
  return (
    <label className="field">{label}
      {long ? <textarea rows={3} value={value} onChange={e => onChange(e.target.value)} />
        : <input type={number ? "number" : "text"} min={number ? 0 : undefined} value={value} onChange={e => onChange(e.target.value)} />}
      {hint && <small>{hint}</small>}
    </label>
  );
}

function Select({ label, value, options, onChange }: FieldProps & { options: string[] }) {
  return (
    <label className="field">{label}
      <select value={value} onChange={e => onChange(e.target.value)}>
        {options.map(option => <option key={option}>{option}</option>)}
      </select>
    </label>
  );
}

/** Conditions compare against a boolean, a number or text. */
function literal(value: string): unknown {
  if (value === "true" || value === "false") return value === "true";
  return value !== "" && String(Number(value)) === value && Number.isFinite(Number(value)) ? Number(value) : value;
}

function Duration({ seconds, onChange }: { seconds: number; onChange: (seconds: number) => void }) {
  const [initial] = useState(() => splitDuration(seconds));
  const [amount, setAmount] = useState(String(initial.amount));
  const [unit, setUnit] = useState<Unit>(initial.unit);

  function update(nextAmount: string, nextUnit: Unit) {
    setAmount(nextAmount);
    setUnit(nextUnit);
    onChange(Number(nextAmount) * units[nextUnit]);
  }

  return <>
    <Field label="Duration" number value={amount} onChange={value => update(value, unit)} hint="Maximum 90 days." />
    <Select label="Unit" value={unit} options={Object.keys(units)} onChange={value => update(amount, value as Unit)} />
  </>;
}

function Headers({ value, onChange }: { value: unknown; onChange: (headers: Record<string, string>) => void }) {
  const [lines, setLines] = useState(() =>
    Object.entries((value ?? {}) as Record<string, string>).map(([name, content]) => `${name}: ${content}`).join("\n"));

  function update(next: string) {
    setLines(next);
    onChange(Object.fromEntries(next.split("\n").filter(line => line.indexOf(":") > 0).map(line => {
      const colon = line.indexOf(":");
      return [line.slice(0, colon).trim(), line.slice(colon + 1).trim()];
    })));
  }

  return <Field label="Headers" long value={lines} onChange={update} hint="One per line, such as Accept: application/json" />;
}

interface Props {
  node: FlowNode;
  canEdit: boolean;
  onChange: (data: Partial<FlowNode["data"]>) => void;
  onDelete: () => void;
}

/** Settings of the selected node. Readers see the same form, disabled. */
export function Properties({ node, canEdit, onChange, onDelete }: Props) {
  const { kind, name, operation, parameters } = node.data;
  const set = (change: Parameters) => onChange({ parameters: { ...parameters, ...change } });
  const input = (label: string, key: string, options: { hint?: string; long?: boolean } = {}) =>
    <Field label={label} value={text(parameters[key])} onChange={value => set({ [key]: value })} {...options} />;

  return <>
    <header><Station type={kind} /><h2>{kind}</h2></header>
    <fieldset disabled={!canEdit}>
      <Field label="ID" value={name} onChange={value => onChange({ name: value })} />
      {kind === "Event" && input("Event type", "eventType", { hint: "For example, user.registered" })}
      {kind === "Timer" && <Duration seconds={Number(parameters.durationSeconds)} onChange={durationSeconds => set({ durationSeconds })} />}
      {kind === "Condition" && <>
        {input("Path", "path", { hint: "For example, event.plan or nodes.check.response.active" })}
        <Select label="Operator" value={text(parameters.operator)} options={operators} onChange={operator => set({ operator })} />
        {parameters.operator !== "exists" && <Field label="Value" value={text(parameters.value)}
          onChange={value => set({ value: literal(value) })} hint={'If the data is missing, the workflow follows "no".'} />}
      </>}
      {kind === "Action" && <>
        <Select label="Operation" value={text(operation)} options={operations}
          onChange={next => onChange({ operation: next, parameters: {} })} />
        {operation === "Send email" && <>
          {input("Recipient", "recipient", { hint: "Use {event.email} to insert event data." })}
          {input("Subject", "subject")}
          {input("Body", "body", { long: true })}
        </>}
        {operation === "Send SMS" && <>{input("Phone", "phone")}{input("Text", "text", { long: true })}</>}
        {operation === "Call webhook" && <>
          {input("URL", "url")}
          <Headers value={parameters.headers} onChange={headers => set({ headers })} />
          {input("Body", "body", { long: true })}
        </>}
      </>}
      {canEdit && <button type="button" className="button danger" onClick={onDelete}>Delete node</button>}
    </fieldset>
  </>;
}
