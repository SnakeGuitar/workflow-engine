import type { Diagram, WorkflowState } from "../types";
import { layoutRoute } from "../diagram";
import { Station } from "./Icons";

const GAP = 56;
const COLUMNS = 6;

/** Draws a workflow as a small metro line. Long workflows are cut after six columns. */
export function RoutePreview({ diagram, state }: { diagram: Diagram; state: WorkflowState }) {
  const stops = layoutRoute(diagram).filter(stop => stop.column < COLUMNS && stop.lane < 3);
  if (stops.length === 0) return <div className={`preview ${state.toLowerCase()}`}><p>No Event yet</p></div>;

  const width = Math.max(...stops.map(stop => stop.column)) * GAP;
  const lanes = Math.max(...stops.map(stop => stop.lane));
  const spacing = lanes === 2 ? 42 : 54;
  const at = new Map(stops.map(stop => [stop.node.id, {
    x: 178 - width / 2 + stop.column * GAP,
    y: 69 + (stop.lane - lanes / 2) * spacing,
  }]));
  return (
    <div className={`preview ${state.toLowerCase()}`}>
      <div className="preview-route">
        <svg width="356" height="138" aria-hidden="true">
          {diagram.edges.map((edge, index) => {
            const from = at.get(edge.source), to = at.get(edge.target);
            return from && to && to.x > from.x && <line key={index} x1={from.x} y1={from.y} x2={to.x} y2={to.y} />;
          })}
        </svg>
        {stops.map(({ node }) => {
          const point = at.get(node.id)!;
          return <div key={node.id} style={{ left: point.x - 16, top: point.y - 16 }}><Station type={node.type} small /></div>;
        })}
      </div>
    </div>
  );
}
