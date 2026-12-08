import { useEffect, useState } from "react";
import { api, ApiError, errorsOf, whenSignedOut } from "./api";
import { Sidebar } from "./components/Sidebar";
import { Editor } from "./pages/Editor";
import { Executions } from "./pages/Executions";
import { Login } from "./pages/Login";
import { Workflows } from "./pages/Workflows";
import { Services } from "./pages/Services";
import { setUnsaved, useRoute } from "./router";
import type { User } from "./types";

export function App() {
  const route = useRoute();
  const [user, setUser] = useState<User | null>();
  const [problem, setProblem] = useState("");

  useEffect(() => {
    whenSignedOut(() => {
      setUnsaved(false);
      setUser(null);
    });
    api.currentUser().then(setUser).catch(error => {
      setUser(null);
      if (!(error instanceof ApiError && error.status === 401)) setProblem(errorsOf(error)[0]);
    });
  }, []);

  if (user === undefined) return null;
  if (user === null) return <Login problem={problem} onSignIn={setUser} />;

  async function signOut() {
    try {
      await api.signOut();
      setProblem("");
      setUnsaved(false);
      setUser(null);
    } catch (error) {
      alert(errorsOf(error)[0]);
    }
  }

  const [, page, id] = route.path.split("/");
  const canEdit = user.role === "Editor";
  return (
    <div className="app">
      <Sidebar user={user} page={page} compact={Boolean(id)} onSignOut={signOut} />
      {page === "executions" ? <Executions canEdit={canEdit} />
        : page === "services" && canEdit ? <Services />
        : id ? <Editor key={route.visit} workflowId={id === "new" ? null : id} canEdit={canEdit} />
        : <Workflows canEdit={canEdit} />}
    </div>
  );
}
