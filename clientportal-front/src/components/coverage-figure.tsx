"use client";

import { Tooltip } from "antd";

const people = (n: number) => `${n} guard${n === 1 ? "" : "s"}`;

/** What an "x / y" figure says in words: how many are in, how many are expected, and the difference. */
function meaning(present: number, required: number, presentLabel: string, requiredLabel: string): string {
  const counts = `${people(present)} ${presentLabel}, ${required} ${requiredLabel}.`;
  if (present < required) return `${counts} ${required - present} short of it.`;
  if (present > required) return `${counts} ${present - required} more than ${requiredLabel}.`;
  return `${counts} Fully covered.`;
}

/** "19 / 25" with its meaning on hover, tap or keyboard focus. */
export function CoverageFigure({
  present,
  required,
  presentLabel = "clocked in",
  requiredLabel = "due",
  onClick,
}: {
  present: number;
  required: number;
  presentLabel?: string;
  requiredLabel?: string;
  /** Opens the list behind the figure. */
  onClick?: () => void;
}) {
  const text = meaning(present, required, presentLabel, requiredLabel);
  if (onClick) {
    return (
      <Tooltip title={`${text} Select to see who.`}>
        <button
          type="button"
          aria-label={`${text} Show who.`}
          className="cursor-pointer border-0 bg-transparent p-0 font-[inherit] text-[inherit] tabular-nums underline decoration-dotted underline-offset-4"
          onClick={(e) => {
            e.stopPropagation();
            onClick();
          }}
        >
          {present} / {required}
        </button>
      </Tooltip>
    );
  }
  return (
    <Tooltip title={text} trigger={["hover", "focus", "click"]}>
      <span tabIndex={0} aria-label={text} className="cursor-help tabular-nums underline decoration-dotted underline-offset-4">
        {present} / {required}
      </span>
    </Tooltip>
  );
}
