import { eventTypeOf } from "../diagram";
import type { Workflow } from "../types";

// Three fixed lines. Each has eight places where a station can be drawn.
const lines = [
  { color: "#2cc28d", path: "M80 64H270Q286 64 297 75L364 142Q386 164 410 164H3000",
    slots: [[80, 64], [130, 64], [180, 64], [230, 64], [440, 164], [530, 164], [590, 164], [700, 164]] },
  { color: "#a283f5", path: "M140 138H510Q526 138 537 149L589 201Q600 212 616 212H3000",
    slots: [[140, 138], [185, 138], [230, 138], [275, 138], [440, 138], [485, 138], [650, 212], [710, 212]] },
  { color: "#2fb4ec", path: "M40 212H300Q320 212 334 198L454 78Q468 64 488 64H3000",
    slots: [[40, 212], [100, 212], [160, 212], [220, 212], [280, 212], [510, 64], [590, 64], [670, 64]] },
];

/** Shows up to three active workflows, with one station per node (eight at most). */
export function NetworkMap({ workflows }: { workflows: Workflow[] }) {
  const shown = workflows.slice(0, lines.length).map((workflow, index) => {
    const { slots, ...line } = lines[index];
    const count = Math.min(workflow.diagram.nodes.length, slots.length);
    const stations = Array.from({ length: count }, (_, n) => slots[count === 1 ? 0 : Math.round(n * (slots.length - 1) / (count - 1))]);
    return { ...line, stations, start: slots[0], name: eventTypeOf(workflow.diagram), id: workflow.id };
  });
  return (
    <svg className="network" height="264" fill="none" aria-hidden="true">
      {shown.map(line => <path key={line.id} d={line.path} stroke={line.color} strokeWidth="10" />)}
      {shown.map(line => (
        <g key={line.id}>
          {line.stations.map(([x, y]) => <circle key={x} cx={x} cy={y} r="9" fill="#111c36" stroke="#fff" strokeWidth="4" />)}
          <text x={line.start[0] - 9} y={line.start[1] - 21}>{line.name.length > 26 ? line.name.slice(0, 25) + "…" : line.name}</text>
        </g>
      ))}
    </svg>
  );
}
