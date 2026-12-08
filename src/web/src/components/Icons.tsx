import type { NodeType } from "../types";

const paths = {
  Event: <path d="M13 2 4 14h7l-1 8 9-12h-7l1-8z" />,
  Condition: <path d="M12 3v6M12 9 5 15v6M12 9l7 6v6" />,
  Timer: <><circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /></>,
  Action: <path d="M21 3 10 14M21 3l-7 18-4-7-7-4 18-7z" />,
  Workflows: <><circle cx="6" cy="5" r="2.5" /><circle cx="18" cy="19" r="2.5" /><path d="M6 7.500v4a3 3 0 0 0 3 3h6a3 3 0 0 1 3 2" /></>,
  Executions: <path d="M3 12a9 9 0 1 0 3-6.700L3 8M3 3v5h5M12 7v5l3 2" />,
  Simulator: <><rect x="3" y="5" width="18" height="14" rx="2" /><path d="m3 7 9 7 9-7" /></>,
  Services: <path d="M9 3v5M15 3v5M6 8h12v3a6 6 0 0 1-12 0V8zM12 17v4" />,
  User: <><circle cx="12" cy="8" r="4" /><path d="M4 21a8 8 0 0 1 16 0" /></>,
  Lock: <><rect x="5" y="11" width="14" height="10" rx="2" /><path d="M8 11V7a4 4 0 0 1 8 0v4" /></>,
  Arrow: <path d="M5 12h14M13 6l6 6-6 6" />,
  Shield: <path d="M12 3 5 6v5c0 5 3 8 7 10 4-2 7-5 7-10V6l-7-3z" />,
  SignOut: <path d="M10 4H5v16h5M15 8l4 4-4 4M19 12H9" />,
};

export function Icon({ name, size = 20 }: { name: keyof typeof paths; size?: number }) {
  return <svg className="icon" width={size} height={size} viewBox="0 0 24 24" aria-hidden="true">{paths[name]}</svg>;
}

/** Colored circle that represents a node type. */
export function Station({ type, small }: { type: NodeType; small?: boolean }) {
  return <span className={`station ${type.toLowerCase()} ${small ? "small" : ""}`}><Icon name={type} size={small ? 16 : 20} /></span>;
}

export function Status({ value }: { value: string }) {
  return <span className={`status ${value.toLowerCase().replace(" ", "-")}`}>{value}</span>;
}

export function Logo() {
  return (
    <svg width="32" height="32" viewBox="0 0 32 32" fill="none" aria-hidden="true">
      <path d="M7 7v8a5 5 0 0 0 5 5h8a5 5 0 0 1 5 5" stroke="#6f95ff" strokeWidth="5" />
      <circle cx="7" cy="7" r="4.5" fill="#111c36" stroke="#fff" strokeWidth="3" />
      <circle cx="25" cy="25" r="4.5" fill="#111c36" stroke="#fff" strokeWidth="3" />
    </svg>
  );
}
