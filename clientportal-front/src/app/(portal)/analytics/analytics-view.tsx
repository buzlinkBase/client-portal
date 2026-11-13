"use client";

import { Segmented } from "antd";
import { PostingNotice } from "@/components/posting-notice";
import { AnalyticsFilterBar, useAnalyticsFilters } from "./analytics-shared";
import { GuardsTab } from "./guards-tab";
import { OverviewTab } from "./overview-tab";
import { PerformanceTab } from "./performance-tab";

const TABS = [
  { value: "overview", label: "Attendance" },
  { value: "performance", label: "Agency performance" },
  { value: "guards", label: "Guards" },
];

/**
 * The analytics page: attendance over a range, how the agency performs for the client, and each guard's record. Only the open tab loads,
 * and within it each section loads when it is scrolled near.
 */
export function AnalyticsView() {
  const { values, set, filters, showLonger } = useAnalyticsFilters();
  const tab = TABS.some((t) => t.value === values.tab) ? values.tab : "overview";

  return (
    <div className="flex flex-col gap-4">
      <div className="rounded-xl bg-white p-4 sm:p-6">
        <h1 className="m-0 text-xl font-semibold">Analytics</h1>
        <p className="mt-0 mb-4 text-sm text-gray-500">Attendance, the agency&apos;s performance and each guard&apos;s record, compared with the same number of days before.</p>
        <div className="mb-3 overflow-x-auto">
          <Segmented value={tab} options={TABS} onChange={(next) => set({ tab: String(next) })} />
        </div>
        <AnalyticsFilterBar />
      </div>

      <PostingNotice from={filters.from} to={filters.to} />

      {tab === "performance" ? <PerformanceTab filters={filters} /> : tab === "guards" ? <GuardsTab filters={filters} /> : <OverviewTab filters={filters} onShowLonger={showLonger} />}
    </div>
  );
}
