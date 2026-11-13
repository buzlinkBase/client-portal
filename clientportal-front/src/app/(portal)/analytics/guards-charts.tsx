"use client";

import { Empty } from "antd";
import type { ReactNode } from "react";
import { BarList, type BarRow } from "@/components/bar-list";
import { Card, pct } from "@/components/blocks";
import { SeriesChart } from "@/components/series-chart";
import type { GuardSummary } from "@/lib/types";

const TOP = 10;

/** On-time bands, best first; a guard with no worked days is left out. */
const BANDS: { label: string; test: (rate: number) => boolean }[] = [
  { label: "100%", test: (r) => r >= 1 },
  { label: "95–99%", test: (r) => r >= 0.95 && r < 1 },
  { label: "90–94%", test: (r) => r >= 0.9 && r < 0.95 },
  { label: "80–89%", test: (r) => r >= 0.8 && r < 0.9 },
  { label: "Under 80%", test: (r) => r < 0.8 },
];

const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? "" : "s"}`;

function Panel({ title, note, empty, children }: { title: string; note: string; empty: string | null; children: ReactNode }) {
  return (
    <div className="flex flex-col gap-1 rounded-lg border border-gray-100 p-3">
      <h3 className="m-0 text-sm font-semibold">{title}</h3>
      <p className="m-0 mb-1 text-xs text-gray-500">{note}</p>
      {empty ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={empty} /> : children}
    </div>
  );
}

/**
 * The guards list as pictures: who is least often on time, who misses or comes late most, who works the most hours, and how on-time the
 * team is overall. Built from the list the page already has; a bar opens the guard's page.
 */
export function GuardCharts({ guards, onSelect }: { guards: GuardSummary[]; onSelect: (guardId: string) => void }) {
  const rated = guards.filter((g) => g.onTimeRate !== null);

  const leastOnTime: BarRow[] = [...rated]
    .sort((a, b) => (a.onTimeRate ?? 0) - (b.onTimeRate ?? 0) || b.lateMinutes - a.lateMinutes)
    .slice(0, TOP)
    .map((g) => ({
      key: g.guardId,
      label: g.guardName,
      segments: [{ value: Math.round((g.onTimeRate ?? 0) * 100), fill: (g.onTimeRate ?? 0) < 0.8 ? "fill-orange-500" : "fill-emerald-500" }],
      display: pct(g.onTimeRate),
    }));

  const mostAbsent: BarRow[] = guards
    .filter((g) => g.absences > 0)
    .sort((a, b) => b.absences - a.absences)
    .slice(0, TOP)
    .map((g) => ({ key: g.guardId, label: g.guardName, segments: [{ value: g.absences, fill: "fill-red-500" }], display: plural(g.absences, "day") }));

  const mostLate: BarRow[] = guards
    .filter((g) => g.lateMinutes > 0)
    .sort((a, b) => b.lateMinutes - a.lateMinutes)
    .slice(0, TOP)
    .map((g) => ({ key: g.guardId, label: g.guardName, segments: [{ value: g.lateMinutes, fill: "fill-amber-500" }], display: `${g.lateMinutes} min` }));

  const mostHours: BarRow[] = [...guards]
    .sort((a, b) => b.regularHours + b.overtimeHours - (a.regularHours + a.overtimeHours))
    .slice(0, TOP)
    .map((g) => ({
      key: g.guardId,
      label: g.guardName,
      segments: [
        { value: g.regularHours, fill: "fill-emerald-500" },
        { value: g.overtimeHours, fill: "fill-amber-400" },
      ],
      display: `${(g.regularHours + g.overtimeHours).toFixed(0)} h`,
    }));

  const spread = BANDS.map((band) => ({
    label: band.label,
    title: `${band.label} on time`,
    values: { guards: rated.filter((g) => band.test(g.onTimeRate ?? 0)).length },
  }));

  return (
    <Card title="At a glance">
      <div className="grid grid-cols-1 gap-3 xl:grid-cols-2">
        <Panel title="Least often on time" note="Share of worked days with no late minutes. Orange: under 80%." empty={leastOnTime.length ? null : "No days worked yet."}>
          <BarList rows={leastOnTime} max={100} label="Guards least often on time" onSelect={onSelect} />
        </Panel>
        <Panel title="On time across the team" note="How many guards fall in each band." empty={rated.length ? null : "No days worked yet."}>
          <SeriesChart series={[{ key: "guards", label: "Guards", fill: "fill-emerald-500", swatch: "bg-emerald-500" }]} points={spread} label="Guards per on-time band" />
        </Panel>
        <Panel title="Most absences" note="Scheduled days with no time-in." empty={mostAbsent.length ? null : "No absences in this range."}>
          <BarList rows={mostAbsent} label="Guards with the most absences" onSelect={onSelect} />
        </Panel>
        <Panel title="Most minutes late" note="All late minutes in the range added up." empty={mostLate.length ? null : "Nobody was late in this range."}>
          <BarList rows={mostLate} label="Guards with the most minutes late" onSelect={onSelect} />
        </Panel>
        <Panel title="Most hours worked" note="Green: regular. Amber: overtime." empty={mostHours.length ? null : "No days worked yet."}>
          <BarList rows={mostHours} label="Guards with the most hours, regular and overtime" onSelect={onSelect} />
        </Panel>
      </div>
    </Card>
  );
}
