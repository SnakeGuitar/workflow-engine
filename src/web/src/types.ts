export type NodeType = "Event" | "Condition" | "Timer" | "Action";
export type WorkflowState = "Draft" | "Active" | "Inactive";
export type Parameters = Record<string, unknown>;

export interface DiagramNode {
  id: string;
  type: NodeType;
  parameters: Parameters;
  position?: { x: number; y: number } | null;
  operation?: string | null;
  connectionId?: string | null;
}

export interface DiagramEdge {
  source: string;
  target: string;
  output?: string | null;
}

export interface Diagram {
  nodes: DiagramNode[];
  edges: DiagramEdge[];
  name?: string | null;
}

export interface Workflow {
  id: string;
  state: WorkflowState;
  version: number;
  diagram: Diagram;
}

export interface User {
  username: string;
  role: "Editor" | "Reader";
}

export type ExecutionState = "Pending" | "Running" | "Waiting" | "Completed" | "Failed";

export interface Execution {
  id: string;
  workflowId: string;
  version: number;
  eventId: string;
  eventType: string;
  state: ExecutionState;
  currentNode: string;
  dueAt: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface Step {
  node: string;
  attempt: number;
  startedAt: string;
  finishedAt: string;
  result: "Success" | "Error";
  input: string;
  detail: string | null;
  error: string | null;
}

export interface ExecutionHistory {
  execution: Execution;
  steps: Step[];
  changes: { source: ExecutionState; target: ExecutionState; timestamp: string }[];
  nodeTypes: Record<string, NodeType>;
  artifacts: { id: string; node: string; fileName: string; size: number; sha256: string; canDownload: boolean }[];
}

export interface Connection {
  id: string;
  provider: string;
  name: string;
  baseUrl: string;
  revoked: boolean;
}

export interface Operation {
  name: string;
  version: string;
  provider: string | null;
  inputs: string[];
  outputs: string[];
}
