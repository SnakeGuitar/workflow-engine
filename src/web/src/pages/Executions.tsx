import { useCallback, useEffect, useState } from "react";
import { api, errorsOf } from "../api";
import { Station, Status } from "../components/Icons";
import { TestEvent } from "../components/TestEvent";
import { titleOf } from "../diagram";
import type { Execution, ExecutionHistory, Workflow } from "../types";

const states = ["All", "Pending", "Running", "Waiting", "Completed", "Failed"];
const refreshEvery = 2000;

/** YYYY-MM-DD HH:mm:ss in the time zone of the browser. */
function dateTime(value: string) {
  const date = new Date(value);
  const two = (part: number) => String(part).padStart(2, "0");
  return `${date.getFullYear()}-${two(date.getMonth() + 1)}-${two(date.getDate())} `
    + `${two(date.getHours())}:${two(date.getMinutes())}:${two(date.getSeconds())}`;
}

export function Executions({ canEdit }: { canEdit: boolean }) {
  const [workflows, setWorkflows] = useState<Workflow[]>([]);
  const [executions, setExecutions] = useState<Execution[]>();
  const [workflowId, setWorkflowId] = useState("");
  const [state, setState] = useState("All");
  const [selected, setSelected] = useState("");
  const [history, setHistory] = useState<ExecutionHistory>();
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [sending, setSending] = useState(false);

  useEffect(() => {
    api.listWorkflows().then(setWorkflows).catch(failure => setError(errorsOf(failure)[0]));
  }, []);

  const shownId = executions?.some(item => item.id === selected) ? selected : executions?.[0]?.id ?? "";

  const poll = useCallback((load: () => Promise<() => void>) => {
    let current = true;
    let timer = 0;
    const next = async () => {
      try {
        const apply = await load();
        if (!current) return;
        apply();
        setError("");
      } catch (failure) {
        if (current) setError(errorsOf(failure)[0]);
      }
      if (current) timer = window.setTimeout(next, refreshEvery);
    };
    void next();
    return () => {
      current = false;
      clearTimeout(timer);
    };
  }, []);

  useEffect(() => poll(async () => {
    const list = await api.listExecutions(workflowId, state === "All" ? "" : state);
    return () => setExecutions(list);
  }), [poll, workflowId, state, notice]);

  useEffect(() => {
    if (!shownId) return;
    return poll(async () => {
      const found = await api.getExecution(shownId);
      return () => setHistory(found);
    });
  }, [poll, shownId]);

  const nameOf = (id: string) => {
    const workflow = workflows.find(item => item.id === id);
    return workflow ? titleOf(workflow.diagram) : "Workflow";
  };

  return (
    <main className="page">
      <div className="page-body executions">
        <div className="executions-head">
          <h1>Executions</h1>
          {canEdit && <button className="button primary" onClick={() => setSending(true)}>Send test event</button>}
        </div>
        {error && <p className="form-error" role="alert">{error}</p>}
        {notice && <p className="notice" role="status">{notice}</p>}
        <div className="filters">
          {states.map(name => <button key={name} aria-pressed={state === name} onClick={() => setState(name)}>{name}</button>)}
          <select aria-label="Workflow" value={workflowId} onChange={event => setWorkflowId(event.target.value)}>
            <option value="">All workflows</option>
            {workflows.map(workflow => <option key={workflow.id} value={workflow.id}>{titleOf(workflow.diagram)}</option>)}
          </select>
        </div>
        {executions?.length === 0 && <div className="nothing">
          <h2>No executions here</h2>
          <p>An execution starts when an event reaches an active workflow.</p>
        </div>}
        {executions && executions.length > 0 && <div className="history">
          <div className="runs">
            {executions.map(item => (
              <button key={item.id} aria-pressed={item.id === shownId} onClick={() => setSelected(item.id)}>
                <span><strong>{nameOf(item.workflowId)}</strong><Status value={item.state} /></span>
                <small>{item.eventType}</small>
                <small>{dateTime(item.createdAt)}</small>
              </button>
            ))}
          </div>
          {history?.execution.id === shownId && <Detail history={history} name={nameOf(history.execution.workflowId)} />}
        </div>}
      </div>
      {sending && <TestEvent workflows={workflows} onClose={() => setSending(false)} onSent={(id, started) => {
        setSending(false);
        setSelected(started[0] ?? "");
        setNotice(started.length === 0 ? `Event ${id} was accepted. No active workflow uses its type.`
          : `Event ${id} started ${started.length} ${started.length === 1 ? "execution" : "executions"}.`);
      }} />}
    </main>
  );
}

function Detail({ history: { execution, steps, changes, nodeTypes, artifacts }, name }: { history: ExecutionHistory; name: string }) {
  const { state, currentNode, dueAt } = execution;
  const finished = state === "Completed" || state === "Failed";
  return (
    <section className="panel" aria-label="Execution history">
      <header>
        <div><h2>{name}</h2><p>Event {execution.eventId}, version {execution.version}</p></div>
        <Status value={state} />
      </header>
      <ol className="timeline">
        {steps.map((step, index) => (
          <li key={index} className={step.result === "Error" ? "failed" : ""}>
            <Station type={nodeTypes[step.node]} />
            <div>
              <code>{step.node}</code>
              <p>{step.input}</p>
              <p className="outcome">{step.result}, attempt {step.attempt}: {step.error ?? step.detail}</p>
            </div>
            <div>
              <time title="Start">{dateTime(step.startedAt)}</time><br />
              <time title="End">{dateTime(step.finishedAt)}</time>
            </div>
          </li>
        ))}
        {!finished && <li className="next">
          <Station type={nodeTypes[currentNode]} />
          <div><code>{currentNode}</code><p>{state === "Waiting" && dueAt ? `Waiting until ${dateTime(dueAt)}` : "In progress"}</p></div>
        </li>}
      </ol>
      {artifacts.length > 0 && <>
        <h3>Files</h3>
        <ul className="service-list">
          {artifacts.map(file => (
            <li key={file.id}>
              <div><code>{file.fileName}</code><p>{file.size} bytes, SHA-256 {file.sha256}</p></div>
              {file.canDownload && <a className="button" href={`/api/artifacts/${file.id}`} download>Download</a>}
            </li>
          ))}
        </ul>
      </>}
      <h3>State changes</h3>
      <ol className="changes">
        {changes.map((change, index) => (
          <li key={index}><span>{change.source} → {change.target}</span><time>{dateTime(change.timestamp)}</time></li>
        ))}
      </ol>
    </section>
  );
}
