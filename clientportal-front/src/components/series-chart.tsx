"use client";

export interface Series {
  key: string;
  label: string;
  /** A Tailwind fill class for the bars, e.g. "fill-emerald-500". */
  fill: string;
  /** The matching background class for the legend swatch, e.g. "bg-emerald-500". */
  swatch: string;
}

export interface SeriesPoint {
  label: string;
  /** Shown in the hover title; defaults to the label. */
  title?: string;
  values: Record<string, number>;
}

const WIDTH = 720;
const HEIGHT = 220;
const PAD = { top: 12, right: 12, bottom: 28, left: 40 };

const format = (value: number) => (Number.isInteger(value) ? String(value) : value.toFixed(1));

/**
 * Grouped bars, one group per point and one bar per series. Plain SVG that scales to its box; hovering a bar shows its figure, and the
 * caller's table or tiles carry the exact numbers for screen readers.
 */
export function SeriesChart({ series, points, label }: { series: Series[]; points: SeriesPoint[]; label: string }) {
  const innerW = WIDTH - PAD.left - PAD.right;
  const innerH = HEIGHT - PAD.top - PAD.bottom;
  const max = Math.max(1, ...points.flatMap((p) => series.map((s) => p.values[s.key] ?? 0)));
  const slot = points.length > 0 ? innerW / points.length : innerW;
  const bar = Math.max(1, Math.min(14, (slot * 0.8) / Math.max(1, series.length)));
  const y = (value: number) => PAD.top + innerH - (value / max) * innerH;
  const labelEvery = Math.max(1, Math.ceil(points.length / 10));

  return (
    <div>
      <div className="mb-2 flex flex-wrap gap-3 text-xs text-gray-500">
        {series.map((s) => (
          <span key={s.key} className="flex items-center gap-1">
            <span className={`inline-block h-2.5 w-2.5 rounded-sm ${s.swatch}`} />
            {s.label}
          </span>
        ))}
      </div>
      <svg viewBox={`0 0 ${WIDTH} ${HEIGHT}`} className="h-56 w-full" role="img" aria-label={label}>
        {[0, 0.5, 1].map((t) => (
          <g key={t}>
            <line x1={PAD.left} x2={WIDTH - PAD.right} y1={PAD.top + innerH * (1 - t)} y2={PAD.top + innerH * (1 - t)} className="stroke-gray-200" />
            <text x={PAD.left - 6} y={PAD.top + innerH * (1 - t) + 4} textAnchor="end" className="fill-gray-400 text-[10px]">
              {format(max * t)}
            </text>
          </g>
        ))}
        {points.map((p, i) => {
          const start = PAD.left + slot * i + (slot - bar * series.length) / 2;
          return (
            <g key={`${p.label}-${i}`}>
              {series.map((s, j) => {
                const value = p.values[s.key] ?? 0;
                return (
                  <rect key={s.key} x={start + bar * j} y={y(value)} width={Math.max(1, bar - 1)} height={PAD.top + innerH - y(value)} rx={2} className={s.fill}>
                    <title>{`${p.title ?? p.label} · ${s.label}: ${format(value)}`}</title>
                  </rect>
                );
              })}
              {i % labelEvery === 0 ? (
                <text x={PAD.left + slot * i + slot / 2} y={HEIGHT - 8} textAnchor="middle" className="fill-gray-500 text-[10px]">
                  {p.label}
                </text>
              ) : null}
            </g>
          );
        })}
      </svg>
    </div>
  );
}
