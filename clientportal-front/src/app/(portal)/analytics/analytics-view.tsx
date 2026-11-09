"use client";

import { Alert, Button, Empty, Progress, Rate, Segmented, Select, Spin, Table } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import Link from "next/link";
import { useMemo } from "react";
import { Card, CompareTile } from "@/components/blocks";
import { MobileRangePicker } from "@/components/mobile-range-picker";
import { SeriesChart, type Series } from "@/components/series-chart";
import { useAnalytics, useSites } from "@/lib/queries";
import type { AnalyticsGuard, PortalAnalytics } from "@/lib/types";

type SiteRow = PortalAnalytics["sites"][number];
import { useUrlFilters } from "@/lib/use-url-filters";

const DATE = "YYYY-MM-DD";

const ANOMALY_LABEL: Record<string, string> = {
  MissingTimeOut: "Missing time-out",
  MissingTimeIn: "Missing time-in",
  DuplicatePunch: "Duplicate punch",
  UnapprovedOvertime: "Unapproved OT",
  Tardiness: "Late",
  Undertime: "Undertime",
};

const HOURS: Series[] = [
  { key: "regular", label: "Regular", fill: "fill-emerald-500", swatch: "bg-emerald-500" },
  { key: "overtime", label: "Overtime", fill: "fill-amber-500", swatch: "bg-amber-500" },
  { key: "nightDiff", label: "Night diff", fill: "fill-indigo-500", swatch: "bg-indigo-500" },
];

const ISSUES: Series[] = [
  { key: "late", label: "Late", fill: "fill-orange-500", swatch: "bg-orange-500" },
  { key: "absent", label: "Absent", fill: "fill-red-500", swatch: "bg-red-500" },
  { key: "anomalies", label: "Flagged by checks", fill: "fill-gray-400", swatch: "bg-gray-400" },
];

const PRESETS = [
  { value: "7", label: "Last 7 days" },
  { value: "30", label: "Last 30 days" },
  { value: "90", label: "Last 90 days" },
];

const DEFAULTS = { days: "30", from: "", to: "", site: "" };

/** The range the filters describe: a custom range when both ends are set, else the last N days up to yesterday. */
function rangeOf(values: typeof DEFAULTS): [Dayjs, Dayjs] {
  if (values.from && values.to) return [dayjs(values.from), dayjs(values.to)];
  const end = dayjs().subtract(1, "day");
  return [end.subtract(Number(values.days) - 1, "day"), end];
}

const span = (from: string, to: string) => `${dayjs(from).format("MMM D")} – ${dayjs(to).format("MMM D, YYYY")}`;

/** Time logs filtered to what a figure counts, so a number leads to its rows. */
function timeLogsLink(data: PortalAnalytics, site: string, extra: Record<string, string> = {}) {
  return `/time-logs?${new URLSearchParams({ from: data.from, to: data.to, ...(site ? { siteId: site } : {}), ...extra })}`;
}

export function AnalyticsView() {
  const sites = useSites();
  const { values, set, clear, active } = useUrlFilters(DEFAULTS);
  const [from, to] = rangeOf(values);
  const analytics = useAnalytics({ from: from.format(DATE), to: to.format(DATE), siteId: values.site || undefined });
  const data = analytics.data;

  const points = useMemo(
    () =>
      (data?.days ?? []).map((d) => ({
        label: dayjs(d.date).format("MMM D"),
        title: dayjs(d.date).format("ddd, MMM D"),
        values: {
          regular: d.totals.regularHours,
          overtime: d.totals.overtimeHours,
          nightDiff: d.totals.nightDiffHours,
          late: d.totals.late,
          absent: d.totals.absent,
          anomalies: d.totals.anomalies,
        },
      })),
    [data],
  );
  const anomalyMax = Math.max(1, ...(data?.anomalies ?? []).map((a) => a.count));

  return (
    <div className="flex flex-col gap-4">
      <div className="rounded-xl bg-white p-4 sm:p-6">
        <h1 className="m-0 text-xl font-semibold">Analytics</h1>
        <p className="mt-0 mb-4 text-sm text-gray-500">Hours, lateness and absences over a range, compared with the same number of days before it.</p>
        <div className="flex flex-wrap items-center gap-2">
          <Segmented
            value={values.from && values.to ? "" : values.days}
            options={PRESETS}
            onChange={(days) => set({ days: String(days), from: "", to: "" })}
          />
          <MobileRangePicker
            value={[from, to]}
            allowClear={false}
            onChange={(value) => {
              if (value?.[0] && value[1]) set({ from: value[0].format(DATE), to: value[1].format(DATE) });
            }}
          />
          <Select
            allowClear
            className="min-w-48"
            placeholder="All sites"
            value={values.site || undefined}
            options={(sites.data ?? []).map((s) => ({ value: s.id, label: s.name }))}
            onChange={(site) => set({ site: site ?? "" })}
          />
          <Button disabled={!active} onClick={clear}>
            Clear filters
          </Button>
        </div>
      </div>

      {analytics.isError ? <Alert type="error" showIcon title={analytics.error instanceof Error ? analytics.error.message : "Analytics could not be loaded."} /> : null}
      {analytics.isLoading ? <Spin /> : null}

      {data ? (
        <>
          <Card title={span(data.from, data.to)} extra={<span className="text-xs text-gray-500">Compared with {span(data.previousFrom, data.previousTo)}</span>}>
            <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-6">
              <CompareTile label="Day records" value={data.current.records} previous={data.previous.records} goodWhen="up" />
              <CompareTile label="Regular hrs" value={data.current.regularHours} previous={data.previous.regularHours} goodWhen="up" decimals={1} />
              <CompareTile label="Overtime hrs" value={data.current.overtimeHours} previous={data.previous.overtimeHours} goodWhen="down" decimals={1} />
              <CompareTile label="Late days" value={data.current.late} previous={data.previous.late} goodWhen="down" />
              <CompareTile label="Absences" value={data.current.absent} previous={data.previous.absent} goodWhen="down" />
              <CompareTile label="Flagged by checks" value={data.current.anomalies} previous={data.previous.anomalies} goodWhen="down" />
            </div>
          </Card>

          {data.current.records === 0 ? (
            <div className="rounded-xl bg-white p-6">
              <Empty description="No time logs in this range yet. They appear once the agency processes the guards' punches.">
                <Button onClick={() => set({ days: "90", from: "", to: "" })}>Show the last 90 days</Button>
              </Empty>
            </div>
          ) : (
            <>
              <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
                <Card title="Hours per day">
                  <SeriesChart series={HOURS} points={points} label="Regular, overtime and night differential hours per day" />
                </Card>
                <Card title="Lateness and absences per day">
                  <SeriesChart series={ISSUES} points={points} label="Late days, absences and checks' findings per day" />
                </Card>
              </div>

              <div className="grid grid-cols-1 gap-4 lg:grid-cols-3">
                <Card title="What the checks found">
                  {data.anomalies.length === 0 ? (
                    <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Nothing flagged in this range." />
                  ) : (
                    <div className="flex flex-col gap-2">
                      {data.anomalies.map((a) => (
                        <div key={a.key}>
                          <div className="flex justify-between text-sm">
                            <span>{ANOMALY_LABEL[a.key] ?? a.key}</span>
                            <span className="font-medium">{a.count}</span>
                          </div>
                          <Progress percent={Math.round((a.count / anomalyMax) * 100)} showInfo={false} size="small" strokeColor="#f59e0b" />
                        </div>
                      ))}
                      <Link className="text-sm" href={timeLogsLink(data, values.site, { anomalous: "true" })}>
                        See these time logs
                      </Link>
                    </div>
                  )}
                </Card>
                <GuardList title="Most often late" guards={data.topLate} empty="Nobody was late in this range." detail={(g) => `${g.days} day${g.days === 1 ? "" : "s"} · ${g.minutes} min`} link={(g) => timeLogsLink(data, values.site, { guard: g.guardName })} />
                <GuardList title="Most often absent" guards={data.topAbsent} empty="No absences in this range." detail={(g) => `${g.days} day${g.days === 1 ? "" : "s"}`} link={(g) => timeLogsLink(data, values.site, { guard: g.guardName })} />
              </div>

              <Card title="Sites">
                <Table<SiteRow>
                  rowKey="siteId"
                  size="small"
                  dataSource={data.sites}
                  pagination={false}
                  scroll={{ x: "max-content" }}
                  columns={[
                    { title: "Site", dataIndex: "siteName" },
                    { title: "Day records", align: "right", render: (_, s) => <Change now={s.current.records} before={s.previous.records} goodWhen="up" /> },
                    { title: "Regular hrs", align: "right", render: (_, s) => <Change now={s.current.regularHours} before={s.previous.regularHours} goodWhen="up" decimals={1} /> },
                    { title: "Overtime hrs", align: "right", render: (_, s) => <Change now={s.current.overtimeHours} before={s.previous.overtimeHours} goodWhen="down" decimals={1} /> },
                    { title: "Late days", align: "right", render: (_, s) => <Change now={s.current.late} before={s.previous.late} goodWhen="down" /> },
                    { title: "Absences", align: "right", render: (_, s) => <Change now={s.current.absent} before={s.previous.absent} goodWhen="down" /> },
                    {
                      title: "Actions",
                      align: "right",
                      fixed: "right",
                      render: (_, s) => (
                        <Button size="small" href={timeLogsLink(data, s.siteId)}>
                          Time logs
                        </Button>
                      ),
                    },
                  ]}
                />
              </Card>
            </>
          )}

          <Card title="Your service ratings">
            {data.ratings.length === 0 ? (
              <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="No ratings in the last six months.">
                <Link href="/ratings">Rate our service</Link>
              </Empty>
            ) : (
              <div className="flex flex-col gap-2">
                {data.ratings.map((m) => (
                  <div key={m.period} className="flex flex-wrap items-center gap-3 text-sm">
                    <span className="w-20 font-medium">{dayjs(`${m.period}-01`).format("MMM YYYY")}</span>
                    <Rate disabled allowHalf value={Math.round(m.average * 2) / 2} className="text-sm" />
                    <span className="text-gray-500">
                      {m.average.toFixed(2)} from {m.count} rating{m.count === 1 ? "" : "s"}
                    </span>
                  </div>
                ))}
              </div>
            )}
          </Card>
        </>
      ) : null}
    </div>
  );
}

function GuardList({ title, guards, empty, detail, link }: { title: string; guards: AnalyticsGuard[]; empty: string; detail: (g: AnalyticsGuard) => string; link: (g: AnalyticsGuard) => string }) {
  return (
    <Card title={title}>
      {guards.length === 0 ? (
        <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={empty} />
      ) : (
        <ol className="m-0 flex list-none flex-col gap-2 p-0">
          {guards.map((g) => (
            <li key={g.guardId} className="flex items-center justify-between gap-2 text-sm">
              <Link href={link(g)}>{g.guardName}</Link>
              <span className="text-gray-500">{detail(g)}</span>
            </li>
          ))}
        </ol>
      )}
    </Card>
  );
}

/** A table figure with its change from the range before. */
function Change({ now, before, goodWhen, decimals = 0 }: { now: number; before: number; goodWhen: "up" | "down"; decimals?: number }) {
  const change = now - before;
  const good = change === 0 ? null : goodWhen === "up" ? change > 0 : change < 0;
  return (
    <span className="whitespace-nowrap">
      {now.toFixed(decimals)}
      {change !== 0 ? (
        <span className={`ml-1 text-xs ${good ? "text-emerald-600" : "text-red-600"}`}>
          ({change > 0 ? "+" : "−"}
          {Math.abs(change).toFixed(decimals)})
        </span>
      ) : null}
    </span>
  );
}

