import type { Edge, Node } from "@xyflow/react";
import type { Diagram, DiagramNode, NodeType, Parameters } from "./types";

export const operators = ["=", "≠", ">", "≥", "<", "≤", "contains", "exists"];
export const units = { seconds: 1, minutes: 60, hours: 3600, days: 86400 };
export type Unit = keyof typeof units;

/**
 * A node on the canvas. React Flow needs an id that never changes,
 * so the ID that the user can edit is kept in `data.name`.
 */
export type FlowNode = Node<{
  name: string;
  kind: NodeType;
  parameters: Parameters;
  operation: string | null;
  connectionId: string | null;
  failed?: boolean;
}, "station">;

export const text = (value: unknown) => value === undefined || value === null ? "" : String(value);

export function toFlow(diagram: Diagram): { nodes: FlowNode[]; edges: Edge[] } {
  const nodes = diagram.nodes.map((node, index): FlowNode => ({
    id: crypto.randomUUID(),
    type: "station",
    position: node.position ?? { x: 0, y: index * 112 },
    data: { name: node.id, kind: node.type, parameters: node.parameters,
      operation: node.operation ?? null, connectionId: node.connectionId ?? null },
  }));
  const idOf = (name: string) => nodes.find(node => node.data.name === name)?.id;
  const edges = diagram.edges.flatMap((edge): Edge[] => {
    const source = idOf(edge.source), target = idOf(edge.target);
    return source && target ? [{ id: crypto.randomUUID(), source, target, sourceHandle: edge.output ?? "next" }] : [];
  });
  return { nodes, edges };
}

export function toDiagram(nodes: FlowNode[], edges: Edge[]): Diagram {
  const names = new Map(nodes.map(node => [node.id, node.data.name]));
  return {
    nodes: nodes.map(({ data, position }) => ({
      id: data.name,
      type: data.kind,
      parameters: data.parameters,
      position: { x: Math.round(position.x), y: Math.round(position.y) },
      operation: data.operation,
      connectionId: data.connectionId,
    })),
    edges: edges.filter(edge => names.has(edge.source) && names.has(edge.target)).map(edge => ({
      source: names.get(edge.source)!,
      target: names.get(edge.target)!,
      output: edge.sourceHandle === "yes" || edge.sourceHandle === "no" ? edge.sourceHandle : null,
    })),
  };
}

/** Connections are saved by node ID, so a repeated or empty ID must be fixed before saving. */
export function idErrors(nodes: FlowNode[]): string[] {
  const names = nodes.map(node => node.data.name);
  return [...new Set(names)].flatMap(name =>
    !/^[A-Za-z][A-Za-z0-9_-]*$/.test(name)
      ? [`${name}: not a valid ID. Start with a letter and use only letters, numbers, - and _.`]
      : names.indexOf(name) !== names.lastIndexOf(name) ? [`${name}: this ID is used more than once`] : []);
}

/** Finds the nodes and connections named by an error message. */
export function locate(error: string): { names: string[]; links: string[] } {
  if (error.startsWith("cycle: ") && error.includes(" -> ")) {
    const names = error.slice("cycle: ".length).split(" -> ");
    return { names, links: names.slice(1).map((name, index) => `${names[index]}>${name}`) };
  }
  return { names: [error.split(":")[0]], links: [] };
}

const initialParameters: Record<NodeType, Parameters> = {
  Event: { eventType: "" },
  Condition: { path: "", operator: "=", value: "" },
  Timer: { durationSeconds: 3600 },
  Action: {},
};

export function newNode(kind: NodeType, position: { x: number; y: number }, taken: string[]): FlowNode {
  const base = kind.toLowerCase();
  let name = base;
  for (let n = 2; taken.includes(name); n++) name = `${base}_${n}`;
  return {
    id: crypto.randomUUID(), type: "station", position, selected: true,
    data: { name, kind, parameters: initialParameters[kind], operation: kind === "Action" ? "Send email" : null, connectionId: null },
  };
}

export function splitDuration(seconds: number): { amount: number; unit: Unit } {
  const unit = (["days", "hours", "minutes"] as const).find(name => seconds > 0 && seconds % units[name] === 0) ?? "seconds";
  return { amount: seconds / units[unit], unit };
}

export function describe({ type, parameters, operation }: Pick<DiagramNode, "type" | "parameters" | "operation">): string {
  switch (type) {
    case "Event": return text(parameters.eventType) || "Choose an event type";
    case "Action": return operation ?? "Choose an operation";
    case "Condition": {
      if (!parameters.path) return "Choose what to compare";
      const subject = text(parameters.path).split(".").slice(-2).join(".");
      return `${subject} ${text(parameters.operator)} ${parameters.operator === "exists" ? "" : text(parameters.value)}`;
    }
    case "Timer": {
      const seconds = Number(parameters.durationSeconds);
      if (!(seconds > 0)) return "Choose how long to wait";
      const { amount, unit } = splitDuration(seconds);
      return `Wait ${amount} ${amount === 1 ? unit.slice(0, -1) : unit}`;
    }
  }
}

export const eventTypeOf = (diagram: Diagram) =>
  text(diagram.nodes.find(node => node.type === "Event")?.parameters.eventType) || "No event type";

/** The name chosen by an Editor, or the event type when there is none. */
export const titleOf = (diagram: Diagram) => diagram.name || eventTypeOf(diagram);

/** Places the nodes reachable from the Event in columns, with "no" branches one lane below. */
export function layoutRoute(diagram: Diagram) {
  const byId = new Map(diagram.nodes.map(node => [node.id, node]));
  const start = diagram.nodes.find(node => node.type === "Event");
  const stops = start ? [{ node: start, column: 0, lane: 0 }] : [];
  for (let index = 0; index < stops.length; index++) {
    const from = stops[index];
    for (const edge of diagram.edges.filter(item => item.source === from.node.id)) {
      const node = byId.get(edge.target);
      if (!node || stops.some(stop => stop.node === node)) continue;
      const column = from.column + 1;
      let lane = from.lane + (edge.output === "no" ? 1 : 0);
      while (stops.some(stop => stop.column === column && stop.lane === lane)) lane++;
      stops.push({ node, column, lane });
    }
  }
  return stops;
}

const words: Record<string, string> = {
  Timer: "wait", Condition: "condition", "Send email": "email", "Send SMS": "SMS", "Call webhook": "webhook",
};

export function summaryOf(diagram: Diagram) {
  const list = layoutRoute(diagram).slice(1).map(({ node }) => words[node.operation ?? node.type] ?? node.type).join(", ");
  return list ? list[0].toUpperCase() + list.slice(1) : "No steps yet";
}
