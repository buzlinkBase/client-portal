"use client";

import { ArrowLeftOutlined } from "@ant-design/icons";
import { Alert, Empty, Skeleton, Table, Tag } from "antd";
import dayjs from "dayjs";
import Link from "next/link";
import { useMemo } from "react";
import { Card, CompareTile, RateTile, Tile } from "@/components/blocks";
import { PostingNotice } from "@/components/posting-notice";
import { SeriesChart, type Series } from "@/components/series-chart";
import { useGuardProfile } from "@/lib/queries";
import type { GuardDay, GuardProfile } from "@/lib/types";
import { AnalyticsFilterBar, failure, span, timeLogsLink, useAnalyticsFilters } from "../../analytics-shared";
import { HOURS, RatingMonths } from "../../overview-tab";
import { FitTable } from "@/components/fit-table";

const MINUTES: Series[] = [
  { key: "late", label: "Late (min)", fill: "fill-orange-500", swatch: "bg-orange-500" },
  { key: "undertime", label: "Left early (min)", fill: "fill-rose-400", swatch: "bg-rose-400" },
];

const WEEKS: Series[] = [{ key: "onTime", label: "On-time %", fill: "fill-emerald-500", swatch: "bg-emerald-500" }];

const DOCUMENT_STATUS: Record<GuardProfile["documents"][number]["status"], { color: string; label: string }> = {
  Valid: { color: "green", label: "Valid" },
  ExpiringSoon: { color: "orange", label: "Expiring soon" },
  Expired: { color: "red", label: "Expired" },
  NoExpiry: { color: "default", label: "No expiry" },
};

const time = (value: string | null) => (value ? dayjs(value).format("h:mm A") : "—");

/** "5 min early", "on time", "12 min late". */
function arrival(minutes: number | null) {
  if (minutes === null) return "—";
  if (minutes === 0) return "On time";
  return minutes < 0 ? `${-minutes} min early` : `${minutes} min late`;
}

/** One guard's record at the client's sites over the range: punctuality, where they worked, documents and ratings. */
export function GuardView({ guardId }: { guardId: string }) {
  const { values, filters } = useAnalyticsFilters();
  const profile = useGuardProfile(guardId, filters);
  const data = profile.data;
  const back = `/analytics?${new URLSearchParams({ tab: "guards", from: filters.from, to: filters.to, ...(values.site ? { site: values.site } : {}) })}`;

  const daily = useMemo(
    () =>
      (data?.days ?? []).map((d) => ({
        label: dayjs(d.date).format("MMM D"),
        title: `${dayjs(d.date).format("ddd, MMM D")} · ${d.siteName}`,
        values: { regular: d.regularHours, overtime: d.overtimeHours, nightDiff: d.nightDiffHours, late: d.lateMinutes, undertime: d.undertimeMinutes },
      })),
    [data],
  );
  const weekly = (data?.weeks ?? []).map((w) => ({
    label: `Wk ${dayjs(w.weekStart).format("MMM D")}`,
    title: `Week of ${dayjs(w.weekStart).format("MMM D")} · ${w.onTime} of ${w.worked} on time`,
    values: { onTime: Math.round((w.onTimeRate ?? 0) * 100) },
  }));

  return (
    <div className="flex flex-col gap-4">
      <div className="cp-card p-4 sm:p-6">
        <Link href={back} className="text-sm">
          <ArrowLeftOutlined /> All guards
        </Link>
        <h1 className="mt-2 mb-0 text-xl font-semibold">{data?.summary.guardName ?? "Guard"}</h1>
        <p className="mt-0 mb-4 text-sm text-gray-500">
          {data?.summary.guardCode ? `${data.summary.guardCode} · ` : ""}
          {span(filters.from, filters.to)} at your properties
        </p>
        <AnalyticsFilterBar />
      </div>

      <PostingNotice from={filters.from} to={filters.to} />

      {profile.isError ? (
        <Alert type="error" showIcon title={failure(profile.error)} action={<Link href={back}>Back to guards</Link>} />
      ) : !data ? (
        <Card title="Loading">
          <Skeleton active paragraph={{ rows: 8 }} title={false} />
        </Card>
      ) : (
        <>
          <Card title="Record">
            <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-6">
              <RateTile label="On time" rate={data.summary.onTimeRate} previous={data.previousOnTimeRate} goodWhen="up" />
              <Tile label="Days worked" value={data.summary.daysWorked} />
              <CompareTile label="Absences" value={data.summary.absences} previous={data.previousAbsences} goodWhen="down" />
              <Tile
                label="Late"
                value={data.summary.lateDays > 0 ? `${data.summary.lateDays}d · ${data.summary.lateMinutes}m` : "0"}
                tone={data.summary.lateDays > 0 ? "warn" : "good"}
              />
              <Tile label="Regular / OT hrs" value={`${data.summary.regularHours.toFixed(1)} / ${data.summary.overtimeHours.toFixed(1)}`} />
              <Tile label="Flagged by checks" value={data.summary.anomalies} tone={data.summary.anomalies > 0 ? "warn" : undefined} />
            </div>
            {data.days.length === 0 && !data.notPosted?.length ? (
              <Empty className="mt-4" description="No days at your properties in this range. Pick a longer range above." />
            ) : null}
          </Card>

          {data.notPosted?.length ? (
            <Card title="Not posted yet" extra={<Tag color="gold">Provisional</Tag>}>
              <p className="mt-0 mb-3 text-sm text-gray-500">
                From the live punches, as on the Overview. These days are not in the figures above until your agency posts them, and lateness and hours may
                still change.
              </p>
              <PendingDayTable days={data.notPosted} />
            </Card>
          ) : null}

          {data.days.length > 0 ? (
            <>
              <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
                <Card title="Hours per day">
                  <SeriesChart series={HOURS} points={daily} label="Regular, overtime and night differential hours per day" />
                </Card>
                <Card title="Late and left-early minutes per day">
                  <SeriesChart series={MINUTES} points={daily} label="Minutes late and minutes left early per day" />
                </Card>
              </div>

              <div className="grid grid-cols-1 gap-4 lg:grid-cols-3">
                <Card title="On time per week">
                  <SeriesChart series={WEEKS} points={weekly} label="Share of worked days on time, per week" />
                </Card>
                <Card title="Where they worked">
                  <Table
                    rowKey={(p) => `${p.siteId}-${p.postName}`}
                    size="small"
                    pagination={false}
                    dataSource={data.places}
                    locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="No days worked." /> }}
                    columns={[
                      {
                        title: "Property · post location",
                        render: (_, p) => (
                          <div>
                            <Link href={timeLogsLink({ ...filters, siteId: p.siteId }, { guard: data.summary.guardName })}>{p.siteName}</Link>
                            <div className="text-xs text-gray-500">{p.postName}</div>
                          </div>
                        ),
                      },
                      { title: "Days", dataIndex: "days", align: "right" },
                      { title: "As reliever", align: "right", render: (_, p) => (p.coverDays > 0 ? <Tag color="cyan">{p.coverDays}</Tag> : 0) },
                    ]}
                  />
                </Card>
                <Card title="Documents and ratings">
                  {data.documents.length === 0 ? (
                    <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="No documents on file." />
                  ) : (
                    <ul className="m-0 mb-3 flex list-none flex-col gap-2 p-0">
                      {data.documents.map((d) => (
                        <li key={`${d.title}-${d.number ?? ""}`} className="flex flex-wrap items-center justify-between gap-2 text-sm">
                          <span>
                            {d.title}
                            {d.expiresOn ? <span className="text-xs text-gray-500"> · expires {dayjs(d.expiresOn).format("MMM D, YYYY")}</span> : null}
                          </span>
                          <Tag color={DOCUMENT_STATUS[d.status].color}>{DOCUMENT_STATUS[d.status].label}</Tag>
                        </li>
                      ))}
                    </ul>
                  )}
                  {data.ratings.length === 0 ? (
                    <p className="m-0 text-sm text-gray-500">
                      No ratings of this guard yet. <Link href="/ratings">Rate this guard</Link>
                    </p>
                  ) : (
                    <RatingMonths months={data.ratings} />
                  )}
                </Card>
              </div>

              <Card title="Day by day" extra={<Link href={timeLogsLink(filters, { guard: data.summary.guardName })}>Open in time logs</Link>}>
                <DayTable days={data.days} />
              </Card>
            </>
          ) : null}
        </>
      )}
    </div>
  );
}

/** The live punches of days not posted yet: where, which shift, in and out, and how late. No hours: those are worked out when posted. */
function PendingDayTable({ days }: { days: GuardDay[] }) {
  return (
    <Table<GuardDay>
      rowKey={(d) => `${d.date}-${d.timeIn ?? ""}-${d.siteName}`}
      size="small"
      dataSource={days}
      pagination={false}
      scroll={{ x: "max-content" }}
      columns={[
        { title: "Date", render: (_, d) => <span className="whitespace-nowrap">{dayjs(d.date).format("ddd, MMM D")}</span> },
        {
          title: "Property · post location",
          render: (_, d) => (
            <div>
              <div>{d.siteName}</div>
              <div className="text-xs text-gray-500">
                {d.postName}
                {d.role && d.role !== "Regular" ? ` · ${d.role}` : ""}
              </div>
            </div>
          ),
        },
        { title: "Shift", dataIndex: "shiftName" },
        {
          title: "In – out",
          render: (_, d) => (
            <span className="font-mono whitespace-nowrap">
              {time(d.timeIn)} – {time(d.timeOut)}
            </span>
          ),
        },
        {
          title: "Arrival",
          render: (_, d) => <span className={d.lateMinutes > 0 ? "text-amber-600" : ""}>{arrival(d.arrivalMinutes)}</span>,
        },
        { title: "Left early", align: "right", render: (_, d) => (d.undertimeMinutes > 0 ? `${d.undertimeMinutes}m` : "—") },
      ]}
    />
  );
}

function DayTable({ days }: { days: GuardDay[] }) {
  return (
    <FitTable<GuardDay>
      rowKey={(d) => `${d.date}-${d.timeIn ?? ""}-${d.siteName}`}
      size="small"
      dataSource={days}
      pagination={{ pageSize: 31, hideOnSinglePage: true, showSizeChanger: false }}
      className="[&_.row-bad>td]:bg-red-500/10! [&_.row-warn>td]:bg-amber-500/10!"
      rowClassName={(d) => (d.absent ? "row-bad" : d.lateMinutes > 0 || d.anomalies > 0 ? "row-warn" : "")}
      columns={[
        {
          title: "Date",
          render: (_, d) => (
            <div className="whitespace-nowrap">
              <div className="font-medium">{dayjs(d.date).format("MMM D")}</div>
              <div className="text-xs text-gray-500">{dayjs(d.date).format("dddd")}</div>
            </div>
          ),
        },
        {
          title: "Property · post location",
          render: (_, d) => (
            <div>
              <div>{d.siteName}</div>
              <div className="text-xs text-gray-500">
                {d.postName}
                {d.role && d.role !== "Regular" ? ` · ${d.role}` : ""}
              </div>
            </div>
          ),
        },
        { title: "Shift", dataIndex: "shiftName" },
        {
          title: "In – out",
          render: (_, d) =>
            d.absent ? (
              <Tag color="red">Absent</Tag>
            ) : d.leaveType && !d.timeIn ? (
              <Tag color="gold">{d.leaveType}</Tag>
            ) : (
              <span className="font-mono whitespace-nowrap">
                {time(d.timeIn)} – {time(d.timeOut)}
              </span>
            ),
        },
        {
          title: "Arrival",
          render: (_, d) => <span className={d.lateMinutes > 0 ? "text-amber-600" : ""}>{arrival(d.arrivalMinutes)}</span>,
        },
        { title: "Reg", align: "right", render: (_, d) => d.regularHours.toFixed(2) },
        { title: "OT", align: "right", render: (_, d) => d.overtimeHours.toFixed(2) },
        { title: "Left early", align: "right", render: (_, d) => (d.undertimeMinutes > 0 ? `${d.undertimeMinutes}m` : "—") },
        { title: "Checks", align: "right", render: (_, d) => (d.anomalies > 0 ? <Tag color="orange">{d.anomalies}</Tag> : "—") },
      ]}
    />
  );
}
