"use client";

import dayjs from "dayjs";
import type { TrendPoint } from "@/lib/types";

const WIDTH = 720;
const HEIGHT = 220;
const PAD = { top: 12, right: 36, bottom: 28, left: 36 };

/**
 * Daily attendance as a chart: grey bars for the people required, filled bars for those present, and a line for the attendance rate
 * (right axis, 0–100%). Plain SVG that scales to its box; the table under it carries the exact figures for screen readers.
 */
export function TrendChart({ points }: { points: TrendPoint[] }) {
  const innerW = WIDTH - PAD.left - PAD.right;
  const innerH = HEIGHT - PAD.top - PAD.bottom;
  const max = Math.max(1, ...points.map((p) => Math.max(p.required, p.present)));
  const slot = points.length > 0 ? innerW / points.length : innerW;
  const bar = Math.max(1, Math.min(18, slot * 0.38));
  const y = (value: number) => PAD.top + innerH - (value / max) * innerH;
  const rateY = (rate: number) => PAD.top + innerH - rate * innerH;
  const x = (i: number) => PAD.left + slot * i + slot / 2;
  const labelEvery = Math.max(1, Math.ceil(points.length / 10));

  const line = points
    .map((p, i) => (p.attendanceRate === null ? null : `${x(i).toFixed(1)},${rateY(p.attendanceRate).toFixed(1)}`))
    .reduce<string[][]>(
      (runs, point) => {
        if (point === null) runs.push([]);
        else runs[runs.length - 1].push(point);
        return runs;
      },
      [[]],
    )
    .filter((run) => run.length > 0);

  return (
    <svg viewBox={`0 0 ${WIDTH} ${HEIGHT}`} className="h-56 w-full" role="img" aria-label="Attendance per day">
      {[0, 0.5, 1].map((t) => (
        <g key={t}>
          <line x1={PAD.left} x2={WIDTH - PAD.right} y1={PAD.top + innerH * (1 - t)} y2={PAD.top + innerH * (1 - t)} className="stroke-gray-200" />
          <text x={PAD.left - 6} y={PAD.top + innerH * (1 - t) + 4} textAnchor="end" className="fill-gray-400 text-[10px]">
            {Math.round(max * t)}
          </text>
          <text x={WIDTH - PAD.right + 6} y={PAD.top + innerH * (1 - t) + 4} className="fill-gray-400 text-[10px]">
            {`${Math.round(t * 100)}%`}
          </text>
        </g>
      ))}
      {points.map((p, i) => (
        <g key={p.date}>
          <rect x={x(i) - bar - 1} y={y(p.required)} width={bar} height={PAD.top + innerH - y(p.required)} rx={2} className="fill-gray-200">
            <title>{`${dayjs(p.date).format("MMM D")}: ${p.required} required`}</title>
          </rect>
          <rect
            x={x(i) + 1}
            y={y(p.present)}
            width={bar}
            height={PAD.top + innerH - y(p.present)}
            rx={2}
            className={p.fromTimeLogs ? "fill-emerald-500" : "fill-emerald-300"}
          >
            <title>{`${dayjs(p.date).format("MMM D")}: ${p.present} present${p.fromTimeLogs ? "" : " (live punches)"}`}</title>
          </rect>
          {i % labelEvery === 0 ? (
            <text x={x(i)} y={HEIGHT - 8} textAnchor="middle" className="fill-gray-500 text-[10px]">
              {dayjs(p.date).format("MMM D")}
            </text>
          ) : null}
        </g>
      ))}
      {line.map((run) => (
        <polyline key={run[0]} points={run.join(" ")} fill="none" strokeWidth={2} className="stroke-sky-600" />
      ))}
    </svg>
  );
}
