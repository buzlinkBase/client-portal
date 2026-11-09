"use client";

export interface BarSegment {
  value: number;
  /** A Tailwind fill class, e.g. "fill-emerald-500". */
  fill: string;
  label?: string;
}

export interface BarRow {
  key: string;
  label: string;
  /** One segment for a plain bar, several for a stacked one. */
  segments: BarSegment[];
  /** What is printed at the end of the bar; defaults to the total. */
  display?: string;
}

const WIDTH = 720;
const ROW = 26;
const LABEL = 210;
const VALUE = 70;

const clip = (text: string, max = 30) => (text.length > max ? `${text.slice(0, max - 1)}…` : text);

/**
 * Horizontal bars, one row per item, names on the left: for rankings where the labels (people, sites) are too long for a column chart.
 * Plain SVG that scales to its box; a row can be clicked to open what it stands for.
 */
export function BarList({ rows, max, label, onSelect }: { rows: BarRow[]; max?: number; label: string; onSelect?: (key: string) => void }) {
  const total = (r: BarRow) => r.segments.reduce((sum, s) => sum + s.value, 0);
  const top = Math.max(1, max ?? Math.max(0, ...rows.map(total)));
  const barArea = WIDTH - LABEL - VALUE;
  const height = Math.max(ROW, rows.length * ROW);

  return (
    <svg viewBox={`0 0 ${WIDTH} ${height}`} className="w-full" role="img" aria-label={label}>
      {rows.map((r, i) => {
        const y = i * ROW;
        let x = LABEL;
        return (
          <g
            key={r.key}
            className={onSelect ? "cursor-pointer [&:hover_text]:fill-primary" : undefined}
            onClick={onSelect ? () => onSelect(r.key) : undefined}
          >
            <title>{`${r.label}: ${r.display ?? total(r)}`}</title>
            <rect x={0} y={y} width={WIDTH} height={ROW} className="fill-transparent" />
            <text x={LABEL - 8} y={y + ROW / 2 + 4} textAnchor="end" className="fill-gray-700 text-[11px]">
              {clip(r.label)}
            </text>
            <rect x={LABEL} y={y + 6} width={barArea} height={ROW - 12} rx={3} className="fill-gray-100" />
            {r.segments.map((s, j) => {
              const w = Math.max(0, (s.value / top) * barArea);
              const segment = <rect key={j} x={x} y={y + 6} width={w} height={ROW - 12} rx={3} className={s.fill} />;
              x += w;
              return segment;
            })}
            <text x={WIDTH - VALUE + 8} y={y + ROW / 2 + 4} className="fill-gray-600 text-[11px]">
              {r.display ?? total(r)}
            </text>
          </g>
        );
      })}
    </svg>
  );
}
