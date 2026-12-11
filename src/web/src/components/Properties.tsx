import { useState } from "react";
import { operators, splitDuration, text, units, type FlowNode, type Unit } from "../diagram";
import type { Connection, Operation, Parameters } from "../types";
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

const messages = ["Send email", "Send SMS", "Call webhook"];
const shopifyOrder = "shopify.order.created";
const labels: Record<string, string> = { groupBy: "Group by column", value: "Value column", data: "CSV data" };
const hints: Record<string, string> = {
  items: "For example, {event.items}", model: "Model name from your OpenAI account", data: "The first line has the column names.",
  latitude: "From -90 to 90. For example, {event.latitude}", longitude: "From -180 to 180. For example, {event.longitude}",
  zones: "One per line: name, latitude, longitude, radius in meters. The first zone that holds the point wins.",
  customer: "For example, {event.customer}", address: "For example, {event.address}",
};
const longInputs = ["content", "instructions", "data", "zones", "items"];

interface Props {
  node: FlowNode;
  operations: Operation[];
  connections: Connection[];
  canEdit: boolean;
  onChange: (data: Partial<FlowNode["data"]>) => void;
  onDelete: () => void;
}

/** Settings of the selected node. Readers see the same form, disabled. */
export function Properties({ node, operations, connections, canEdit, onChange, onDelete }: Props) {
  const { kind, name, operation, connectionId, parameters } = node.data;
  const chosen = operations.find(item => item.name === operation);
  const names = [...messages, ...operations.map(item => item.name).filter(item => !messages.includes(item))];
  // Operations of another Editor are not in the catalog, so their saved parameters are shown instead.
  const inputs = chosen?.inputs ?? Object.keys(parameters);
  const connection = (label: string, provider: string | null | undefined, empty: string, change: (id: string | null) => void) => (
    <label className="field">{label}
      <select value={connectionId ?? ""} onChange={event => change(event.target.value || null)}>
        <option value="">{empty}</option>
        {connections.filter(item => item.id === connectionId || (!item.revoked && item.provider === provider))
          .map(item => <option key={item.id} value={item.id}>{item.name}{item.revoked ? " (revoked)" : ""}</option>)}
        {connectionId && !connections.some(item => item.id === connectionId) && <option value={connectionId}>Connection of the owner</option>}
      </select>
    </label>
  );
  const set = (change: Parameters) => onChange({ parameters: { ...parameters, ...change } });
  const input = (label: string, key: string, options: { hint?: string; long?: boolean } = {}) =>
    <Field label={label} value={text(parameters[key])} onChange={value => set({ [key]: value })} {...options} />;

  return <>
    <header><Station type={kind} /><h2>{kind}</h2></header>
    <fieldset disabled={!canEdit}>
      <Field label="ID" value={name} onChange={value => onChange({ name: value })} />
      {kind === "Event" && <>
        {input("Event type", "eventType", { hint: "For example, user.registered" })}
        {(connectionId || connections.some(item => item.provider === "shopify")) && connection("Source", "shopify", "Events API", id =>
          onChange({ connectionId: id, parameters: id ? { eventType: shopifyOrder } : parameters }))}
        {connectionId && <small>Data: {"{event.orderId}"} and {"{event.items}"}.</small>}
      </>}
      {kind === "Timer" && <Duration seconds={Number(parameters.durationSeconds)} onChange={durationSeconds => set({ durationSeconds })} />}
      {kind === "Condition" && <>
        {input("Path", "path", { hint: "For example, event.plan or nodes.check.response.active" })}
        <Select label="Operator" value={text(parameters.operator)} options={operators} onChange={operator => set({ operator })} />
        {parameters.operator !== "exists" && <Field label="Value" value={text(parameters.value)}
          onChange={value => set({ value: literal(value) })} hint={'If the data is missing, the workflow follows "no".'} />}
      </>}
      {kind === "Action" && <>
        <Select label="Operation" value={text(operation)} options={operation && !names.includes(operation) ? [...names, operation] : names}
          onChange={next => onChange({ operation: next, connectionId: null, parameters: next === "local.document" ? { format: "docx" } : {} })} />
        {(chosen?.provider || connectionId) && connection("Connection", chosen?.provider, "Choose a connection", id => onChange({ connectionId: id }))}
        {operation && !messages.includes(operation) && <>
          {inputs.map(key => key === "format"
            ? <Select key={key} label="Format" value={text(parameters.format)} options={["docx", "pptx", "xlsx"]} onChange={format => set({ format })} />
            : <Field key={key} label={labels[key] ?? key[0].toUpperCase() + key.slice(1)} value={text(parameters[key])} hint={hints[key]}
                long={longInputs.includes(key)} onChange={value => set({ [key]: value })} />)}
          {chosen && chosen.outputs.length > 0 && <small>Later nodes can use {chosen.outputs.map(item => `{nodes.${name}.response.${item}}`).join(", ")}.</small>}
        </>}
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
