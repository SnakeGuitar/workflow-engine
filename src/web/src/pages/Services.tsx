import { useEffect, useState, type FormEvent } from "react";
import { api, errorsOf } from "../api";
import { Status } from "../components/Icons";
import type { Connection, Operation } from "../types";

const providers: Record<string, string> = { openai: "OpenAI", shopify: "Shopify", other: "Another HTTP service" };
const builtIn = ["openai", "shopify", "local"];

/** Reads a form as text and clears it only after a successful request. */
function useForm(send: (values: Record<string, string>) => Promise<void>) {
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    setBusy(true);
    try {
      await send(Object.fromEntries(new FormData(form)) as Record<string, string>);
      form.reset();
      setError("");
    } catch (failure) {
      setError(errorsOf(failure)[0]);
    } finally {
      setBusy(false);
    }
  }
  return { submit, busy, problem: error && <p className="form-error" role="alert">{error}</p> };
}

export function Services() {
  const [connections, setConnections] = useState<Connection[]>([]);
  const [operations, setOperations] = useState<Operation[]>([]);
  const [error, setError] = useState("");
  const [provider, setProvider] = useState("openai");

  async function refresh() {
    const [nextConnections, nextOperations] = await Promise.all([api.listConnections(), api.listOperations()]);
    setConnections(nextConnections);
    setOperations(nextOperations.filter(item => item.provider && !builtIn.includes(item.provider)));
  }
  const load = () => refresh().catch(failure => setError(errorsOf(failure)[0]));
  useEffect(() => void load(), []);

  async function revoke({ id, name }: Connection) {
    if (!confirm(`Revoke ${name}? Workflows that use it will stop working.`)) return;
    try {
      await api.revokeConnection(id);
    } catch (failure) {
      setError(errorsOf(failure)[0]);
    }
    await load();
  }

  const connect = useForm(async values => {
    await api.connect({ ...values, provider: provider === "other" ? values.service : provider });
    await refresh();
  });
  const publish = useForm(async values => {
    const list = (text: string) => text.split(/[\n,]/).map(item => item.trim()).filter(Boolean);
    await api.publishOperation({
      name: `${values.provider}.${values.name}`, version: "", provider: values.provider, method: values.method, path: values.path,
      body: values.body.trim() || null, inputs: list(values.inputs),
      outputs: Object.fromEntries(list(values.outputs).map(line => {
        const [name, ...path] = line.split("=");
        return [name.trim(), path.join("=").trim()];
      })),
    });
    await refresh();
  });

  return (
    <main className="page">
      <div className="page-body executions">
        <h1>Services</h1>
        {error && <p className="form-error" role="alert">{error}</p>}
        <div className="services">
          <section className="panel">
            <header><div><h2>Your connections</h2><p>Only you can use them. Keys are stored encrypted and never shown again.</p></div></header>
            <ul className="service-list">
              {connections.map(item => (
                <li key={item.id}>
                  <div>
                    <strong>{item.name}</strong>
                    <p>{providers[item.provider] ?? item.provider}, {item.baseUrl}</p>
                    {item.provider === "shopify" && !item.revoked && <p>Webhook URL: <code>{location.origin}/api/hooks/{item.id}</code></p>}
                  </div>
                  {item.revoked ? <Status value="Revoked" /> : <button className="button danger" onClick={() => revoke(item)}>Revoke</button>}
                </li>
              ))}
              {connections.length === 0 && <li>No connections yet.</li>}
            </ul>
            <h3>Add a connection</h3>
            <form onSubmit={connect.submit}>
              {connect.problem}
              <label className="field">Service
                <select value={provider} onChange={event => setProvider(event.target.value)}>
                  {Object.entries(providers).map(([id, name]) => <option key={id} value={id}>{name}</option>)}
                </select>
              </label>
              <label className="field">Name<input name="name" required maxLength={80} /></label>
              {provider === "other" && <label className="field">Service ID
                <input name="service" required placeholder="crm" /><small>Operations with the same ID can use this connection.</small>
              </label>}
              {provider !== "openai" && <label className="field">{provider === "shopify" ? "Store address" : "Address"}
                <input name="baseUrl" required placeholder={provider === "shopify" ? "https://my-store.myshopify.com" : "https://api.example.com"} />
              </label>}
              {provider === "other" && <label className="field">Header for the key
                <input name="headerName" placeholder="Authorization" /><small>Leave it and the key empty if the service needs no key.</small>
              </label>}
              <label className="field">{provider === "shopify" ? "Webhook signing secret" : "Key"}
                <input name="credential" type="password" autoComplete="off" required={provider !== "other"} />
                {provider === "other" && <small>Include the prefix if the service uses one, such as Bearer.</small>}
              </label>
              <button className="button primary" disabled={connect.busy}>Connect</button>
            </form>
          </section>
          <section className="panel">
            <header><div><h2>Your operations</h2><p>Describe an HTTP call to use it as an action in the editor.</p></div></header>
            <ul className="service-list">
              {operations.map(item => (
                <li key={item.name}><div><code>{item.name}</code>
                  <p>Version {item.version}. Inputs: {item.inputs.join(", ") || "none"}. Outputs: {item.outputs.join(", ") || "none"}.</p></div></li>
              ))}
              {operations.length === 0 && <li>No operations yet.</li>}
            </ul>
            <h3>Add an operation or a new version</h3>
            <form onSubmit={publish.submit}>
              {publish.problem}
              <label className="field">Service ID<input name="provider" required placeholder="crm" /></label>
              <label className="field">Operation name<input name="name" required placeholder="createContact" /></label>
              <label className="field">Method
                <select name="method" defaultValue="POST">{["GET", "POST", "PUT", "PATCH", "DELETE"].map(name => <option key={name}>{name}</option>)}</select>
              </label>
              <label className="field">Path<input name="path" required placeholder="/contacts/{input.id}" /></label>
              <label className="field">JSON body<textarea name="body" rows={3} spellCheck={false} placeholder={'{"name": "{input.name}"}'} /></label>
              <label className="field">Inputs<input name="inputs" placeholder="id, name" /></label>
              <label className="field">Outputs<textarea name="outputs" rows={2} spellCheck={false} placeholder="contactId = data.id" />
                <small>One per line: name = place in the JSON answer.</small></label>
              <button className="button primary" disabled={publish.busy}>Save operation</button>
            </form>
          </section>
        </div>
      </div>
    </main>
  );
}
