"use client";

import { SearchOutlined } from "@ant-design/icons";
import { Alert, Empty, Input, Segmented, Tag } from "antd";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useMemo, useState } from "react";
import { Card, pct } from "@/components/blocks";
import { type AnalyticsFilters, useGuardSummaries } from "@/lib/queries";
import type { GuardSummary } from "@/lib/types";
import { failure, guardLink, span } from "./analytics-shared";
import { GuardCharts } from "./guards-charts";
import { FitTable } from "@/components/fit-table";

/** Below this on-time share a guard's row is marked, so the ones to talk to stand out. */
const LOW_ON_TIME = 0.8;

type Show = "all" | "late" | "absent";

/** Every guard who worked the client's sites over the range, with their record; a row opens the guard's page. */
export function GuardsTab({ filters }: { filters: AnalyticsFilters }) {
  const router = useRouter();
  const guards = useGuardSummaries(filters);
  const [search, setSearch] = useState("");
  const [show, setShow] = useState<Show>("all");

  const rows = useMemo(() => {
    const term = search.trim().toLowerCase();
    return (guards.data ?? []).filter(
      (g) =>
        (!term || `${g.guardName} ${g.guardCode}`.toLowerCase().includes(term)) &&
        (show === "all" || (show === "late" ? g.lateDays > 0 : g.absences > 0)),
    );
  }, [guards.data, search, show]);

  return (
    <>
      {guards.data && guards.data.length > 0 ? <GuardCharts guards={rows} onSelect={(id) => router.push(guardLink(id, filters))} /> : null}
      <Card title={`Guards · ${span(filters.from, filters.to)}`}>
        <div className="mb-3 flex flex-wrap items-center gap-2">
          <Input allowClear className="max-w-xs" prefix={<SearchOutlined />} placeholder="Search guard name or code" value={search} onChange={(e) => setSearch(e.target.value)} />
          <Segmented<Show>
            value={show}
            onChange={setShow}
            options={[
              { value: "all", label: "All" },
              { value: "late", label: "Were late" },
              { value: "absent", label: "Had absences" },
            ]}
          />
          {guards.data ? (
            <span className="text-xs text-gray-500">
              {rows.length} of {guards.data.length} guard{guards.data.length === 1 ? "" : "s"}
            </span>
          ) : null}
        </div>
        {guards.isError ? (
          <Alert type="error" showIcon title={failure(guards.error)} />
        ) : (
          <FitTable<GuardSummary>
            rowKey="guardId"
            size="small"
            loading={!guards.data}
            dataSource={rows}
            pagination={{ pageSize: 25, hideOnSinglePage: true, showSizeChanger: false }}
            className="[&_.row-warn>td]:bg-amber-500/10! [&_tbody>tr]:cursor-pointer"
            rowClassName={(g) => (g.onTimeRate !== null && g.onTimeRate < LOW_ON_TIME) || g.absences > 0 ? "row-warn" : ""}
            onRow={(g) => ({ onClick: () => router.push(guardLink(g.guardId, filters)) })}
            locale={{
              emptyText: <Empty description={guards.data?.length ? "No guards match the search." : "No guard worked your properties in this range."} />,
            }}
            columns={[
              {
                title: "Guard",
                sorter: (a, b) => a.guardName.localeCompare(b.guardName),
                defaultSortOrder: "ascend",
                render: (_, g) => (
                  <div>
                    <Link href={guardLink(g.guardId, filters)} className="font-medium" onClick={(e) => e.stopPropagation()}>
                      {g.guardName}
                    </Link>
                    {g.guardCode ? <div className="text-xs text-gray-500">{g.guardCode}</div> : null}
                  </div>
                ),
              },
              { title: "Days worked", dataIndex: "daysWorked", align: "right", sorter: (a, b) => a.daysWorked - b.daysWorked },
              {
                title: "On time",
                align: "right",
                sorter: (a, b) => (a.onTimeRate ?? 2) - (b.onTimeRate ?? 2),
                render: (_, g) => <span className={g.onTimeRate !== null && g.onTimeRate < LOW_ON_TIME ? "font-medium text-amber-600" : ""}>{pct(g.onTimeRate)}</span>,
              },
              {
                title: "Late",
                align: "right",
                sorter: (a, b) => a.lateMinutes - b.lateMinutes,
                render: (_, g) => (g.lateDays > 0 ? `${g.lateDays} day${g.lateDays === 1 ? "" : "s"} · ${g.lateMinutes} min` : "—"),
              },
              {
                title: "Absences",
                align: "right",
                sorter: (a, b) => a.absences - b.absences,
                render: (_, g) => (g.absences > 0 ? <Tag color="red">{g.absences}</Tag> : 0),
              },
              { title: "Regular hrs", align: "right", sorter: (a, b) => a.regularHours - b.regularHours, render: (_, g) => g.regularHours.toFixed(1) },
              { title: "OT hrs", align: "right", sorter: (a, b) => a.overtimeHours - b.overtimeHours, render: (_, g) => g.overtimeHours.toFixed(1) },
              { title: "Flagged by checks", dataIndex: "anomalies", align: "right", sorter: (a, b) => a.anomalies - b.anomalies },
              { title: "Properties", dataIndex: "sites", align: "right" },
            ]}
          />
        )}
      </Card>
    </>
  );
}
