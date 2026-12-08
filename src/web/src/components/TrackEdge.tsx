import { BaseEdge, getSmoothStepPath, type EdgeProps } from "@xyflow/react";

/** A connection drawn as a metro track. One that goes back up passes to the left of the nodes. */
export function TrackEdge(props: EdgeProps) {
  const { sourceX, sourceY, targetX, targetY } = props;
  const goesBack = targetY < sourceY;
  const [path, labelX, labelY] = getSmoothStepPath({
    ...props,
    borderRadius: 14,
    centerX: goesBack ? Math.min(sourceX, targetX) - 150 : undefined,
    // Nodes that are close together need a shorter straight part, or the track would zigzag.
    offset: goesBack ? 20 : Math.min(20, (targetY - sourceY) / 2 - 1),
  });
  return <BaseEdge id={props.id} path={path} style={props.style} markerEnd={props.markerEnd} interactionWidth={24}
    label={props.label} labelX={labelX} labelY={labelY} labelBgPadding={[8, 3]} labelBgBorderRadius={10} />;
}
