import { useEffect, useState } from "react";

// Small hash router: #/workflows, #/workflows/new, #/workflows/<id>, #/executions.
let current = location.hash || "#/workflows";
let unsaved = false;

export function setUnsaved(value: boolean) {
  unsaved = value;
}

/** Changes the address without loading the page again, used after the first save. */
export function replaceHash(hash: string) {
  history.replaceState(null, "", hash);
  current = hash;
}

export function useRoute() {
  const [route, setRoute] = useState({ path: current, visit: 0 });
  useEffect(() => {
    const onChange = () => {
      const next = location.hash || "#/workflows";
      if (next === current) return;
      if (unsaved && !confirm("Leave without saving your changes?")) {
        history.replaceState(null, "", current);
        return;
      }
      unsaved = false;
      current = next;
      setRoute(previous => ({ path: next, visit: previous.visit + 1 }));
    };
    addEventListener("hashchange", onChange);
    return () => removeEventListener("hashchange", onChange);
  }, []);
  return route;
}
