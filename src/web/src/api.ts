import type { Connection, Diagram, Execution, ExecutionHistory, Operation, User, Workflow } from "./types";

export class ApiError extends Error {
  constructor(public status: number, public errors: string[]) {
    super(errors.join("\n"));
  }
}

let onSignedOut = () => {};
export function whenSignedOut(callback: () => void) {
  onSignedOut = callback;
}

async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  let response: Response;
  try {
    response = await fetch("/api" + path, {
      method,
      headers: body === undefined ? undefined : { "Content-Type": "application/json" },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch {
    throw new ApiError(0, ["The server cannot be reached. Check that the API is running."]);
  }
  const text = await response.text();
  if (response.ok) return (text ? JSON.parse(text) : undefined) as T;

  if (response.status === 401) onSignedOut();
  let errors: string[] = [];
  try {
    const problem = JSON.parse(text);
    errors = problem.errors instanceof Array ? problem.errors : problem.error ? [problem.error] : [];
  } catch {
    // The response has no JSON body.
  }
  if (errors.length === 0) {
    errors = [response.status === 403 ? "Your role cannot make this change."
      : response.status === 404 ? "This item does not exist."
      : response.status >= 500 ? "The server is not responding correctly. Check that the API is running."
      : `The request failed (${response.status}).`];
  }
  throw new ApiError(response.status, errors);
}

export const api = {
  currentUser: () => request<User>("GET", "/session"),
  signIn: (username: string, password: string) => request<User>("POST", "/session", { username, password }),
  signOut: () => request<void>("DELETE", "/session"),
  listWorkflows: () => request<Workflow[]>("GET", "/workflows"),
  getWorkflow: (id: string) => request<Workflow>("GET", `/workflows/${id}`),
  createWorkflow: (diagram: Diagram) => request<Workflow>("POST", "/workflows", diagram),
  saveWorkflow: (id: string, diagram: Diagram) => request<Workflow>("PUT", `/workflows/${id}`, diagram),
  validate: (id: string) => request<{ errors: string[] }>("POST", `/workflows/${id}/validate`),
  activate: (id: string) => request<Workflow>("POST", `/workflows/${id}/activate`),
  deactivate: (id: string) => request<Workflow>("POST", `/workflows/${id}/deactivate`),
  listConnections: () => request<Connection[]>("GET", "/connections"),
  connect: (values: Record<string, string>) => request<Connection>("POST", "/connections", values),
  revokeConnection: (id: string) => request<void>("DELETE", `/connections/${id}`),
  listOperations: () => request<Operation[]>("GET", "/operations"),
  publishOperation: (descriptor: unknown) => request<unknown>("POST", "/operations", descriptor),
  getSample: () => request<Diagram>("GET", "/samples/activation-reminder"),
  listExecutions: (workflowId: string, state: string) => {
    const query = new URLSearchParams();
    if (workflowId) query.set("workflowId", workflowId);
    if (state) query.set("state", state);
    return request<Execution[]>("GET", `/executions?${query}`);
  },
  getExecution: (id: string) => request<ExecutionHistory>("GET", `/executions/${id}`),
  sendTestEvent: (type: string, data: unknown) =>
    request<{ id: string; executions: string[] }>("POST", "/events/test", { type, data }),
};

export const errorsOf = (error: unknown) => error instanceof ApiError ? error.errors : [String(error)];
