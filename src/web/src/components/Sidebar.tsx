import type { User } from "../types";
import { Icon, Logo } from "./Icons";

interface Props {
  user: User;
  page: string;
  compact: boolean;
  onSignOut: () => void;
}

export function Sidebar({ user, page, compact, onSignOut }: Props) {
  const link = (name: "Workflows" | "Executions" | "Services") => {
    const path = name.toLowerCase();
    return (
      <a href={`#/${path}`} title={name} aria-label={name} aria-current={page === path ? "page" : undefined}>
        <Icon name={name} /><span>{name}</span>
      </a>
    );
  };
  return (
    <aside className={compact ? "sidebar compact" : "sidebar"}>
      <div className="brand"><Logo /><span>Workflow Engine</span></div>
      <nav>{link("Workflows")}{link("Executions")}{user.role === "Editor" && link("Services")}
        {user.role === "Editor" && <a href="/simulator/" target="_blank" title="Simulator" aria-label="Simulator">
          <Icon name="Simulator" /><span>Simulator</span>
        </a>}
      </nav>
      <div className="account">
        <div className="who"><strong>{user.username}</strong><small>Role: {user.role}</small></div>
        <button onClick={onSignOut} title="Sign out" aria-label="Sign out"><Icon name="SignOut" size={18} /><span>Sign out</span></button>
      </div>
    </aside>
  );
}
