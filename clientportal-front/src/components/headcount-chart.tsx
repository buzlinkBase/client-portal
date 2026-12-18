"use client";

import { CoverageFigure } from "@/components/coverage-figure";

export interface HeadcountRow {
  key: string;
  label: string;
  sublabel?: string;
  required: number;
  present: number;
  notYetIn: number;
  absent: number;
  late: number;
  undertime: number;
}

const SEGMENTS = [
  { id: "present", label: "Clocked in", bar: "bg-emerald-500", dot: "bg-emerald-500" },
  { id: "notYetIn", label: "Not yet in", bar: "bg-gray-300", dot: "bg-gray-300" },
  { id: "absent", label: "Absent", bar: "bg-red-500", dot: "bg-red-500" },
] as const;

/** Horizontal bars of guards per row (shift, site…): clocked in / not yet in / absent, with a tick at the required headcount. */
export function HeadcountChart({
  rows,
  ariaLabel,
  onSelect,
  onFigure,
}: {
  rows: HeadcountRow[];
  ariaLabel: string;
  onSelect?: (key: string) => void;
  onFigure?: (key: string) => void;
}) {
  const max = Math.max(1, ...rows.map((r) => Math.max(r.required, r.present + r.notYetIn + r.absent)));
  const pct = (n: number) => `${(n / max) * 100}%`;

  return (
    <div role="group" aria-label={ariaLabel}>
      <ul className="m-0 flex list-none flex-col gap-3 p-0">
        {rows.map((r) => (
          <li key={r.key}>
            <div className="mb-1 flex flex-wrap items-baseline gap-x-2 text-sm">
              {onSelect ? (
                <button type="button" className="cursor-pointer border-0 bg-transparent p-0 font-medium text-emerald-700 hover:underline" onClick={() => onSelect(r.key)}>
                  {r.label}
                </button>
              ) : (
                <span className="font-medium">{r.label}</span>
              )}
              {r.sublabel ? <span className="text-xs text-gray-500">{r.sublabel}</span> : null}
              <span className="ml-auto">
                <CoverageFigure present={r.present} required={r.required} onClick={onFigure && (() => onFigure(r.key))} />
              </span>
            </div>
            <div className="relative h-4 overflow-hidden rounded bg-gray-100">
              <div className="flex h-full">
                {SEGMENTS.map((s) => (
                  <div
                    key={s.id}
                    className={s.bar}
                    style={{ width: pct(r[s.id]) }}
                    title={`${s.label}: ${r[s.id]}`}
                  />
                ))}
              </div>
              {r.required > 0 ? (
                <div
                  className="absolute top-0 h-full w-0.5 bg-gray-800"
                  style={{ left: `calc(${pct(r.required)} - 1px)` }}
                  title={`Due: ${r.required}`}
                />
              ) : null}
            </div>
            {r.late > 0 || r.undertime > 0 ? (
              <div className="mt-0.5 text-xs text-amber-600">
                {r.late > 0 ? `${r.late} late` : ""}
                {r.late > 0 && r.undertime > 0 ? " · " : ""}
                {r.undertime > 0 ? `${r.undertime} left early` : ""}
              </div>
            ) : null}
          </li>
        ))}
      </ul>
      <div className="mt-3 flex flex-wrap gap-x-4 gap-y-1 text-xs text-gray-500">
        {SEGMENTS.map((s) => (
          <span key={s.id} className="inline-flex items-center gap-1">
            <span className={`inline-block h-2.5 w-2.5 rounded-sm ${s.dot}`} />
            {s.label}
          </span>
        ))}
        <span className="inline-flex items-center gap-1">
          <span className="inline-block h-3 w-0.5 bg-gray-800" />
          Due
        </span>
      </div>
    </div>
  );
}

/** Site × shift grid: each cell is clocked-in / required, shaded by how well the shift is covered. */
export function CoverageMatrix({
  sites,
  shifts,
  cells,
  onCell,
}: {
  sites: { id: string; name: string }[];
  shifts: string[];
  cells: Map<string, { present: number; required: number }>;
  onCell?: (siteId: string, shift: string) => void;
}) {
  const tone = (present: number, required: number) => {
    if (required === 0) return "bg-gray-50 text-gray-500";
    const ratio = present / required;
    if (ratio >= 1) return "bg-emerald-100 text-emerald-800";
    if (ratio >= 0.5) return "bg-amber-100 text-amber-800";
    return "bg-red-100 text-red-800";
  };

  return (
    <div className="overflow-x-auto">
      <table className="w-full border-separate border-spacing-1 text-sm">
        <thead>
          <tr>
            <th className="text-left font-medium text-gray-500">Property</th>
            {shifts.map((s) => (
              <th key={s} className="text-center font-medium text-gray-500">
                {s}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {sites.map((site) => (
            <tr key={site.id}>
              <td className="whitespace-nowrap pr-2">{site.name}</td>
              {shifts.map((shift) => {
                const cell = cells.get(`${site.id}|${shift}`);
                return (
                  <td
                    key={shift}
                    className={`rounded px-2 py-1 text-center tabular-nums ${cell ? tone(cell.present, cell.required) : "text-gray-300"}`}
                  >
                    {cell ? <CoverageFigure present={cell.present} required={cell.required} onClick={onCell && (() => onCell(site.id, shift))} /> : "—"}
                  </td>
                );
              })}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
