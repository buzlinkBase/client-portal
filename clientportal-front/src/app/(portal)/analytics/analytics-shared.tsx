"use client";

import { Button, Segmented, Select } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import type { ReactNode } from "react";
import { MobileRangePicker } from "@/components/mobile-range-picker";
import { type AnalyticsFilters, useSites } from "@/lib/queries";
import { useUrlFilters } from "@/lib/use-url-filters";

export const DATE = "YYYY-MM-DD";

const PRESETS = [
  { value: "7", label: "Last 7 days" },
  { value: "30", label: "Last 30 days" },
  { value: "90", label: "Last 90 days" },
];

/** Kept in the address, so a filtered view (and a guard's page opened from it) keeps the same range and site. */
const DEFAULTS = { tab: "overview", days: "30", from: "", to: "", site: "" };

/** The range the filters describe: a custom range when both ends are set, else the last N days up to yesterday. */
function rangeOf(values: typeof DEFAULTS): [Dayjs, Dayjs] {
  if (values.from && values.to) return [dayjs(values.from), dayjs(values.to)];
  const end = dayjs().subtract(1, "day");
  return [end.subtract(Number(values.days) - 1, "day"), end];
}

/** The analytics filters from the address, and what the API needs from them. */
export function useAnalyticsFilters() {
  const url = useUrlFilters(DEFAULTS);
  const [from, to] = rangeOf(url.values);
  const filters: AnalyticsFilters = { from: from.format(DATE), to: to.format(DATE), siteId: url.values.site || undefined };
  // The tab is where you are, not a filter: clearing filters keeps it.
  const active = !!(url.values.from || url.values.to || url.values.site || url.values.days !== DEFAULTS.days);
  const clear = () => url.set({ days: DEFAULTS.days, from: "", to: "", site: "" });
  const showLonger = () => url.set({ days: "90", from: "", to: "" });
  return { ...url, active, clear, range: [from, to] as [Dayjs, Dayjs], filters, showLonger };
}

/** The range presets, a custom range, the site and "Clear filters"; `extra` goes at the end of the row. */
export function AnalyticsFilterBar({ extra }: { extra?: ReactNode }) {
  const sites = useSites();
  const { values, set, clear, active, range } = useAnalyticsFilters();
  return (
    <div className="flex flex-wrap items-center gap-2">
      <Segmented value={values.from && values.to ? "" : values.days} options={PRESETS} onChange={(days) => set({ days: String(days), from: "", to: "" })} />
      <MobileRangePicker
        value={range}
        allowClear={false}
        onChange={(value) => {
          if (value?.[0] && value[1]) set({ from: value[0].format(DATE), to: value[1].format(DATE) });
        }}
      />
      <Select
        allowClear
        className="min-w-48"
        placeholder="All properties"
        value={values.site || undefined}
        options={(sites.data ?? []).map((s) => ({ value: s.id, label: s.name }))}
        onChange={(site) => set({ site: site ?? "" })}
      />
      <Button disabled={!active} onClick={clear}>
        Clear filters
      </Button>
      {extra}
    </div>
  );
}

export const span = (from: string, to: string) => `${dayjs(from).format("MMM D")} – ${dayjs(to).format("MMM D, YYYY")}`;

/** Time logs filtered to what a figure counts, so a number leads to its rows. */
export function timeLogsLink(filters: AnalyticsFilters, extra: Record<string, string> = {}) {
  return `/time-logs?${new URLSearchParams({ from: filters.from, to: filters.to, ...(filters.siteId ? { siteId: filters.siteId } : {}), ...extra })}`;
}

/** A guard's analytics page for the same range and site. */
export function guardLink(guardId: string, filters: AnalyticsFilters) {
  return `/analytics/guards/${guardId}?${new URLSearchParams({ from: filters.from, to: filters.to, ...(filters.siteId ? { site: filters.siteId } : {}) })}`;
}

export const failure = (error: unknown) => (error instanceof Error ? error.message : "This section could not be loaded.");

/** A change in hours or days, shown with one decimal; "—" when there is nothing to measure. */
export const amount = (value: number | null, unit: string) => (value === null ? "—" : `${value.toFixed(1)} ${unit}`);
