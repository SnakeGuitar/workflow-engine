import { useState, type FormEvent } from "react";
import { api, ApiError, errorsOf } from "../api";
import { Icon, Logo, Station } from "../components/Icons";
import type { NodeType, User } from "../types";

const stops: [number, number, NodeType, string, string][] = [
  [120, 330, "Event", "user.registered", "A new user signs up"],
  [120, 440, "Timer", "wait", "2 hours"],
  [210, 570, "Condition", "is_active", "Not yet? Keep going"],
  [300, 700, "Action", "remind", "Send the reminder email"],
  [300, 790, "Action", "support", "Text the support team"],
];

export function Login({ problem, onSignIn }: { problem: string; onSignIn: (user: User) => void }) {
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [visible, setVisible] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState(problem);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      onSignIn(await api.signIn(username, password));
    } catch (failure) {
      setError(failure instanceof ApiError && failure.status === 401
        ? "Wrong username or password, or the account is locked." : errorsOf(failure)[0]);
      setBusy(false);
    }
  }

  return (
    <main className="login">
      <section className="login-map">
        <svg className="login-lines" width="800" height="900" fill="none" aria-hidden="true">
          <g strokeWidth="12" opacity="0.5">
            <path d="M820 300H680Q660 300 646 314L554 406Q540 420 540 440V1600" stroke="#087db4" />
            <path d="M700-20V480Q700 500 686 514L634 566Q620 580 620 600V1600" stroke="#7447d6" />
            <path d="M-20 866H440Q460 866 474 852L546 780Q560 766 580 766H820" stroke="#0b8a5f" />
          </g>
          <path d="M120 330V450Q120 480 141 501L279 639Q300 660 300 690V790" stroke="#6f95ff" strokeWidth="14" />
        </svg>
        <header>
          <div className="brand"><Logo /><span>Workflow Engine</span></div>
          <h1>Draw the route.<br />Events do the rest.</h1>
        </header>
        {stops.map(([x, y, type, id, text]) => (
          <div className="login-stop" key={id} style={{ left: x - 20, top: y - 20 }}>
            <Station type={type} /><p><code>{id}</code>{text}</p>
          </div>
        ))}
      </section>
      <section className="login-panel">
        <svg className="login-lines" width="640" height="900" fill="none" aria-hidden="true">
          <g strokeWidth="12" opacity="0.28">
            <path d="M-10 300H190Q210 300 224 286L386 124Q400 110 420 110H2400" stroke="#087db4" />
            <path d="M-10 766H360Q380 766 394 752L582 564Q596 550 596 530V-20" stroke="#0b8a5f" />
          </g>
        </svg>
        <form className="ticket" onSubmit={submit}>
          <div className="ticket-body">
            <h2>Welcome back</h2>
            <p className="ticket-intro">Two stops to your workflows.</p>
            <div className="login-route">
              <div className="stop">
                <span className="dot"><Icon name="User" /></span>
                <label className="field">Username
                  <input value={username} onChange={e => setUsername(e.target.value)} autoComplete="username" autoFocus required />
                </label>
              </div>
              <div className="stop">
                <span className="dot"><Icon name="Lock" /></span>
                <label className="field">Password
                  <input type={visible ? "text" : "password"} value={password} onChange={e => setPassword(e.target.value)}
                    autoComplete="current-password" required />
                </label>
                <button type="button" className="show" onClick={() => setVisible(!visible)}
                  aria-label={visible ? "Hide password" : "Show password"}>{visible ? "Hide" : "Show"}</button>
              </div>
              <div className="stop">
                <span className="dot end"><Icon name="Arrow" size={16} /></span>
                <button className="button primary" disabled={busy}>{busy ? "Signing in…" : "Sign in"}</button>
              </div>
            </div>
            {error && <p className="form-error" role="alert">{error}</p>}
          </div>
          <footer><Icon name="Shield" />5 failed attempts lock the account for 5 minutes.</footer>
        </form>
      </section>
    </main>
  );
}
