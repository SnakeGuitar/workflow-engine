import { useEffect, useState } from "react";
import { api, errorsOf } from "../api";
import { Status } from "../components/Icons";
import { NetworkMap } from "../components/NetworkMap";
import { RoutePreview } from "../components/RoutePreview";
import { summaryOf, titleOf } from "../diagram";
import type { Workflow } from "../types";

const filters = ["All", "Active", "Draft", "Inactive"] as const;

export function Workflows({ canEdit }: { canEdit: boolean }) {
  const [workflows, setWorkflows] = useState<Workflow[]>();
  const [filter, setFilter] = useState<(typeof filters)[number]>("All");
  const [error, setError] = useState("");

  useEffect(() => {
    api.listWorkflows().then(list => setWorkflows(list.sort((a, b) =>
      a.state.localeCompare(b.state) || titleOf(a.diagram).localeCompare(titleOf(b.diagram)))))
      .catch(failure => setError(errorsOf(failure)[0]));
  }, []);

  const all = workflows ?? [];
  const matching = (name: string) => all.filter(workflow => name === "All" || workflow.state === name);
  const active = matching("Active");
  const visible = matching(filter);
  const repeated = (name: string) => all.filter(workflow => titleOf(workflow.diagram) === name).length > 1;

  return (
    <main className="page">
      <header className="hero">
        <NetworkMap workflows={active} />
        <div>
          <h1>Workflows</h1>
          <p>{!workflows ? "Loading your lines…"
            : active.length === 0 ? "No lines in service yet."
            : `${active.length} ${active.length === 1 ? "line" : "lines"} in service, ready for the next event.`}</p>
          {canEdit && <a className="button primary" href="#/workflows/new">New workflow</a>}
        </div>
      </header>
      <div className="page-body">
        {error && <p className="form-error" role="alert">{error}</p>}
        {workflows && <div className="filters">
          {filters.map(name => (
            <button key={name} aria-pressed={filter === name} onClick={() => setFilter(name)}>
              {name} <span>{matching(name).length}</span>
            </button>
          ))}
        </div>}
        {workflows && visible.length === 0 && <div className="nothing">
          <h2>{filter === "All" ? "No workflows yet" : `No ${filter.toLowerCase()} workflows`}</h2>
          {filter === "All" && canEdit && <p>Create one to draw your first route.</p>}
        </div>}
        <div className="cards">
          {visible.map(({ id, state, version, diagram }) => {
            const name = titleOf(diagram);
            return (
              <a className="card" key={id} href={`#/workflows/${id}`}>
                <RoutePreview diagram={diagram} state={state} />
                <div className="card-info">
                  <div><h2>{name}</h2><Status value={state} /></div>
                  <p>{summaryOf(diagram)}</p>
                  <footer>
                    <span>{version === 0 ? "Not activated yet" : `Version ${version}`}{repeated(name) && `, ID ${id.slice(0, 4)}`}</span>
                    <strong>{canEdit ? "Open" : "View"} →</strong>
                  </footer>
                </div>
              </a>
            );
          })}
        </div>
      </div>
    </main>
  );
}
