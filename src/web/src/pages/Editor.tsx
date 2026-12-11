import { useEffect, useMemo, useState, type DragEvent } from "react";
import {
  addEdge, Background, BackgroundVariant, Controls, MarkerType, ReactFlow, ReactFlowProvider,
  useEdgesState, useNodesState, useReactFlow, type Connection, type Edge,
} from "@xyflow/react";
import { api, ApiError, errorsOf } from "../api";
import { Station, Status } from "../components/Icons";
import { Properties } from "../components/Properties";
import { StationNode } from "../components/StationNode";
import { TrackEdge } from "../components/TrackEdge";
import { eventTypeOf, idErrors, locate, newNode, toDiagram, toFlow, type FlowNode } from "../diagram";
import { replaceHash, setUnsaved } from "../router";
import type { Connection as Account, Diagram, NodeType, Operation, WorkflowState } from "../types";

const nodeTypes = { station: StationNode };
const edgeTypes = { track: TrackEdge };
const palette: [NodeType, string][] = [
  ["Event", "Starts the workflow"],
  ["Condition", "Splits into yes or no"],
  ["Timer", "Waits, then continues"],
  ["Action", "Message, service or file"],
];
// Leaves room for the floating panels.
const fit = { padding: { top: "30px", bottom: "30px", left: "290px", right: "360px" }, maxZoom: 1 } as const;
const emptyDiagram = JSON.stringify({ nodes: [], edges: [], name: null });

/** The part of a diagram that validation looks at: everything except positions. */
const contentOf = (diagram: Diagram) =>
  JSON.stringify([diagram.nodes.map(node => ({ ...node, position: null })), diagram.edges]);

interface Outcome {
  title: string;
  errors: string[];
  message?: string;
}

interface Props {
  workflowId: string | null;
  canEdit: boolean;
}

export function Editor(props: Props) {
  return <ReactFlowProvider><Canvas {...props} /></ReactFlowProvider>;
}

function Canvas({ workflowId, canEdit }: Props) {
  const flow = useReactFlow<FlowNode>();
  const [nodes, setNodes, onNodesChange] = useNodesState<FlowNode>([]);
  const [name, setName] = useState("");
  const [edges, setEdges, onEdgesChange] = useEdgesState<Edge>([]);
  const [info, setInfo] = useState<{ id: string | null; state: WorkflowState; version: number }>(
    { id: workflowId, state: "Draft", version: 0 });
  const [services, setServices] = useState<{ operations: Operation[]; connections: Account[] }>({ operations: [], connections: [] });
  const [saved, setSaved] = useState(emptyDiagram);
  const [result, setResult] = useState<Outcome & { content: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [loading, setLoading] = useState(workflowId !== null);
  const [loadError, setLoadError] = useState("");

  const diagram = useMemo((): Diagram => ({ ...toDiagram(nodes, edges), name: name.trim() || null }), [nodes, edges, name]);
  const serialized = JSON.stringify(diagram);
  const content = contentOf(diagram);
  const unsaved = canEdit && !loading && serialized !== saved;
  // A result disappears as soon as the diagram it describes changes.
  const shownResult = result?.content === content ? result : null;
  const selected = nodes.filter(node => node.selected);
  const locked = busy || loading;

  function show(next: Diagram) {
    const converted = toFlow(next);
    setNodes(converted.nodes);
    setEdges(converted.edges);
    setName(next.name ?? "");
    setTimeout(() => void flow.fitView(fit), 50);
    return JSON.stringify({ ...toDiagram(converted.nodes, converted.edges), name: next.name ?? null });
  }

  useEffect(() => {
    if (!workflowId) return;
    let current = true;
    api.getWorkflow(workflowId).then(workflow => {
      if (!current) return;
      setInfo(workflow);
      setSaved(show(workflow.diagram));
      setLoading(false);
    }).catch(error => current && setLoadError(errorsOf(error)[0]));
    return () => { current = false; };
  }, [workflowId]);

  useEffect(() => {
    Promise.all([api.listOperations(), canEdit ? api.listConnections() : Promise.resolve([])])
      .then(([operations, connections]) => setServices({ operations, connections }))
      .catch(error => setLoadError(errorsOf(error)[0]));
  }, [canEdit]);

  useEffect(() => {
    setUnsaved(unsaved);
    if (!unsaved) return;
    const warn = (event: BeforeUnloadEvent) => event.preventDefault();
    addEventListener("beforeunload", warn);
    return () => removeEventListener("beforeunload", warn);
  }, [unsaved]);

  /** Runs one request at a time and shows the outcome, or the errors, in the result panel. */
  async function run(failure: string, action: () => Promise<Outcome | null>) {
    setBusy(true);
    try {
      const outcome = await action();
      setResult(outcome && { ...outcome, content });
    } catch (error) {
      setResult({ content, title: failure, errors: errorsOf(error) });
    } finally {
      setBusy(false);
    }
  }

  /** The API validates and activates the stored diagram, so both actions save first. */
  async function save(): Promise<string> {
    const errors = idErrors(nodes);
    if (errors.length > 0) throw new ApiError(0, errors);
    if (info.id && !unsaved) return info.id;
    const workflow = info.id ? await api.saveWorkflow(info.id, diagram) : await api.createWorkflow(diagram);
    if (!info.id) replaceHash(`#/workflows/${workflow.id}`);
    setInfo(workflow);
    setSaved(serialized);
    return workflow.id;
  }

  const onSave = () => run("Could not save", async () => {
    await save();
    return null;
  });
  const onValidate = () => run("Could not validate", async () => {
    const { errors } = await api.validate(await save());
    return errors.length === 0 ? { title: "Workflow is valid", errors, message: "No problems found." }
      : { title: `${errors.length} ${errors.length === 1 ? "problem" : "problems"} to fix`, errors };
  });
  const onActivate = () => run("Could not activate", async () => {
    const workflow = await api.activate(await save());
    setInfo(workflow);
    return { title: "Workflow activated", errors: [], message: `Version ${workflow.version} is now active.` };
  });
  const onDeactivate = () => run("Could not deactivate", async () => {
    setInfo(await api.deactivate(info.id!));
    return { title: "Workflow deactivated", errors: [], message: "New events will not start it." };
  });

  function addNode(kind: NodeType, screen: { x: number; y: number }) {
    const point = flow.screenToFlowPosition(screen);
    setNodes(list => [...list.map(node => ({ ...node, selected: false })),
      newNode(kind, { x: point.x - 118, y: point.y - 34 }, list.map(node => node.data.name))]);
  }

  function onDrop(event: DragEvent) {
    event.preventDefault();
    const kind = event.dataTransfer.getData("application/workflow-node");
    if (canEdit && !locked && palette.some(([type]) => type === kind)) {
      addNode(kind as NodeType, { x: event.clientX, y: event.clientY });
    }
  }

  // Each output holds one connection, so a new one replaces the previous one.
  const onConnect = (connection: Connection) => setEdges(list => addEdge(connection,
    list.filter(edge => edge.source !== connection.source || edge.sourceHandle !== connection.sourceHandle)));

  function selectFailed(error: string) {
    const { names } = locate(error);
    const target = nodes.find(node => names.includes(node.data.name));
    if (target) setNodes(list => list.map(node => ({ ...node, selected: node.id === target.id })));
  }

  const failures = (shownResult?.errors ?? []).map(locate);
  const failedNames = new Set(failures.flatMap(failure => failure.names));
  const failedLinks = new Set(failures.flatMap(failure => failure.links));
  const nameOf = new Map(nodes.map(node => [node.id, node.data.name]));
  const shownNodes = nodes.map(node =>
    failedNames.has(node.data.name) ? { ...node, data: { ...node.data, failed: true } } : node);
  const shownEdges = edges.map(edge => {
    const failed = failedLinks.has(`${nameOf.get(edge.source)}>${nameOf.get(edge.target)}`);
    const color = failed ? "#c92a2a" : info.state === "Active" || edge.selected ? "#2454e6" : "#8492a8";
    return {
      ...edge,
      type: "track",
      style: { stroke: color, strokeWidth: 5 },
      markerEnd: { type: MarkerType.ArrowClosed, color, width: 28, height: 28, markerUnits: "userSpaceOnUse" },
      label: edge.sourceHandle === "next" ? undefined : edge.sourceHandle,
    };
  });

  if (loadError) {
    return <main className="page"><div className="nothing"><h2>{loadError}</h2><a href="#/workflows">Back to workflows</a></div></main>;
  }

  const version = info.version > 0 ? `Version ${info.version}` : "";
  const saveState = !canEdit || loading ? "" : unsaved ? "Unsaved changes" : info.id ? "Saved" : "Not saved";
  return (
    <main className="editor">
      <header className="editor-bar">
        <h1>{loading ? "Loading…" : canEdit
          ? <input aria-label="Workflow name" maxLength={80} value={name} disabled={busy} onChange={event => setName(event.target.value)}
              placeholder={nodes.length > 0 ? eventTypeOf(diagram) : "New workflow"} />
          : name || eventTypeOf(diagram)}</h1>
        <Status value={info.state} />
        {!canEdit && <Status value="View only" />}
        <p>{[version, saveState].filter(Boolean).join(", ")}</p>
        {canEdit && <>
          <button className="button" disabled={locked || !unsaved} onClick={onSave}>Save</button>
          <button className="button" disabled={locked || nodes.length === 0} onClick={onValidate}>Validate</button>
          {info.state === "Active" && <button className="button danger" disabled={locked} onClick={onDeactivate}>Deactivate</button>}
          <button className="button primary" disabled={locked || nodes.length === 0} onClick={onActivate}>
            {info.state === "Active" ? "Activate changes" : "Activate"}
          </button>
        </>}
      </header>
      <div className="canvas" onDrop={onDrop} onDragOver={event => event.preventDefault()}>
        <ReactFlow
          nodes={shownNodes} edges={shownEdges} nodeTypes={nodeTypes} edgeTypes={edgeTypes}
          onNodesChange={onNodesChange} onEdgesChange={onEdgesChange} onConnect={onConnect}
          isValidConnection={connection => connection.source !== connection.target}
          nodesDraggable={canEdit} nodesConnectable={canEdit} edgesFocusable={canEdit}
          deleteKeyCode={canEdit ? ["Delete", "Backspace"] : null}
          connectionRadius={30} minZoom={0.3} maxZoom={1.5}
        >
          <Background variant={BackgroundVariant.Dots} gap={24} size={2} color="#c5cfdd" />
          <Controls position="bottom-right" showInteractive={false} fitViewOptions={fit} />
        </ReactFlow>

        {canEdit && !loading && nodes.length === 0 && <div className="start">
          <Station type="Event" />
          <h2>Every route starts with an Event</h2>
          <p>Drag one here to begin.</p>
          <button className="button" disabled={busy} onClick={() => run("Could not open the example", async () => {
            show(await api.getSample());
            return null;
          })}>Use the activation reminder example</button>
        </div>}

        {canEdit && <aside className="float palette">
          <h2>Add a node</h2>
          <p>Drag it onto the canvas.</p>
          {palette.map(([kind, description]) => (
            <button key={kind} draggable disabled={loading} onDragStart={event => {
              event.dataTransfer.setData("application/workflow-node", kind);
              event.dataTransfer.effectAllowed = "copy";
            }} onClick={event => {
              // Clicking also works, for keyboards and touch screens.
              const area = event.currentTarget.closest(".canvas")!.getBoundingClientRect();
              addNode(kind, { x: area.left + area.width / 2 - 40, y: area.top + 80 + (nodes.length * 100) % (area.height - 160) });
            }}>
              <Station type={kind} small /><span><strong>{kind}</strong>{description}</span>
            </button>
          ))}
        </aside>}

        <aside className="float properties">
          {selected.length === 1 ? <Properties key={selected[0].id} node={selected[0]} canEdit={canEdit} {...services}
            onChange={data => setNodes(list => list.map(node =>
              node.id === selected[0].id ? { ...node, data: { ...node.data, ...data } } : node))}
            onDelete={() => void flow.deleteElements({ nodes: [{ id: selected[0].id }] })} />
            : <><h2>Properties</h2><p>Select a node to {canEdit ? "edit" : "see"} its settings.</p></>}
        </aside>

        {shownResult && <section className={`float result ${shownResult.errors.length > 0 ? "bad" : "good"}`} role="status">
          <h2>{shownResult.title}</h2>
          {shownResult.message && <p>{shownResult.message}</p>}
          {shownResult.errors.map((error, index) => <button key={index} onClick={() => selectFailed(error)}>{error}</button>)}
        </section>}
      </div>
    </main>
  );
}
