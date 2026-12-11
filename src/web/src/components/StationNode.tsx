import { Handle, Position, type NodeProps } from "@xyflow/react";
import { describe, type FlowNode } from "../diagram";
import { Station } from "./Icons";

/** How a workflow node looks on the canvas. */
export function StationNode({ data, selected }: NodeProps<FlowNode>) {
  const { kind, name, parameters, operation, failed } = data;
  return (
    <div className={`flow-node ${selected ? "selected" : ""} ${failed ? "failed" : ""}`}>
      {kind !== "Event" && <Handle type="target" position={Position.Top} />}
      <Station type={kind} />
      <div className="flow-node-text"><code>{name}</code><p>{describe({ type: kind, parameters, operation })}</p></div>
      {kind === "Condition" ? <>
        <Handle type="source" position={Position.Bottom} id="yes" style={{ left: "25%" }} title="yes" />
        <Handle type="source" position={Position.Bottom} id="no" style={{ left: "75%" }} title="no" />
      </> : <Handle type="source" position={Position.Bottom} id="next" />}
    </div>
  );
}
