"use client";

import { ClockCircleOutlined } from "@ant-design/icons";
import { Alert, Button, Empty, Progress, Rate, Skeleton, Table } from "antd";
import dayjs from "dayjs";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { BarList } from "@/components/bar-list";
import { useMemo } from "react";
import { RowAction } from "@/components/row-action";
import { Card, CompareTile } from "@/components/blocks";
import { LazySection } from "@/components/lazy-section";
import { SeriesChart, type Series } from "@/components/series-chart";
import {
  type AnalyticsFilters,
  useAnalyticsBreakdown,
  useAnalyticsDays,
  useAnalyticsRatings,
  useAnalyticsPosts,
  useAnalyticsSites,
  useAnalyticsSummary,
} from "@/lib/queries";
import type { AnalyticsGuard, AnalyticsSite } from "@/lib/types";
import { failure, guardLink, span, timeLogsLink } from "./analytics-shared";

export const ANOMALY_LABEL: Record<string, string> = {
  MissingTimeOut: "Missing time-out",
  MissingTimeIn: "Missing time-in",
  UnapprovedOvertime: "Unapproved OT",
  Tardiness: "Late",
  Undertime: "Undertime",
};

export const HOURS: Series[] = [
  { key: "regular", label: "Regular", fill: "fill-emerald-500", swatch: "bg-emerald-500" },
  { key: "overtime", label: "Overtime", fill: "fill-amber-500", swatch: "bg-amber-500" },
  { key: "nightDiff", label: "Night diff", fill: "fill-indigo-500", swatch: "bg-indigo-500" },
];

const ISSUES: Series[] = [
  { key: "late", label: "Late", fill: "fill-orange-500", swatch: "bg-orange-500" },
  { key: "absent", label: "Absent", fill: "fill-red-500", swatch: "bg-red-500" },
  { key: "anomalies", label: "Flagged by checks", fill: "fill-gray-400", swatch: "bg-gray-400" },
];

/** The attendance overview: the headline at once, every other section when scrolled near. */
export function OverviewTab({ filters, onShowLonger }: { filters: AnalyticsFilters; onShowLonger: () => void }) {
  return (
    <>
      <SummarySection filters={filters} onShowLonger={onShowLonger} />

      <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
        <LazySection title="Hours per day" tall>
          <DaysSection filters={filters} kind="hours" />
        </LazySection>
        <LazySection title="Lateness and absences per day" tall>
          <DaysSection filters={filters} kind="issues" />
        </LazySection>
      </div>

      <LazySection title="What the checks found">
        <BreakdownSection filters={filters} />
      </LazySection>

      <LazySection title="Properties">
        <SitesSection filters={filters} />
      </LazySection>

      <LazySection title="Post locations">
        <PostsSection filters={filters} />
      </LazySection>

      <LazySection title="Your service ratings">
        <RatingsSection filters={filters} />
      </LazySection>
    </>
  );
}

function SummarySection({ filters, onShowLonger }: { filters: AnalyticsFilters; onShowLonger: () => void }) {
  const summary = useAnalyticsSummary(filters);
  const data = summary.data;
  if (summary.isError) return <Alert type="error" showIcon title={failure(summary.error)} />;
  if (!data)
    return (
      <Card title={span(filters.from, filters.to)}>
        <Skeleton active paragraph={{ rows: 2 }} title={false} />
      </Card>
    );
  return (
    <Card title={span(data.from, data.to)} extra={<span className="text-xs text-gray-500">Compared with {span(data.previousFrom, data.previousTo)}</span>}>
      <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-6">
        <CompareTile href={timeLogsLink(filters)} label="Day records" value={data.current.records} previous={data.previous.records} goodWhen="up" />
        <CompareTile href={timeLogsLink(filters)} label="Regular hrs" value={data.current.regularHours} previous={data.previous.regularHours} goodWhen="up" decimals={1} />
        <CompareTile href={timeLogsLink(filters)} label="Overtime hrs" value={data.current.overtimeHours} previous={data.previous.overtimeHours} goodWhen="down" decimals={1} />
        <CompareTile href={timeLogsLink(filters)} label="Late days" value={data.current.late} previous={data.previous.late} goodWhen="down" />
        <CompareTile href={timeLogsLink(filters)} label="Absences" value={data.current.absent} previous={data.previous.absent} goodWhen="down" />
        <CompareTile href={timeLogsLink(filters, { anomalous: "true" })} label="Flagged by checks" value={data.current.anomalies} previous={data.previous.anomalies} goodWhen="down" />
      </div>
      {data.current.records === 0 ? (
        <Empty className="mt-4" description="No time logs in this range yet. They appear once the agency processes the guards' punches.">
          <Button onClick={onShowLonger}>Show the last 90 days</Button>
        </Empty>
      ) : null}
    </Card>
  );
}

function DaysSection({ filters, kind }: { filters: AnalyticsFilters; kind: "hours" | "issues" }) {
  // Both charts read the same call; React Query shares it, so it is fetched once.
  const days = useAnalyticsDays(filters);
  const points = useMemo(
    () =>
      (days.data ?? []).map((d) => ({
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
    [days.data],
  );

  return (
    <Card title={kind === "hours" ? "Hours per day" : "Lateness and absences per day"}>
      {days.isError ? (
        <Alert type="error" showIcon title={failure(days.error)} />
      ) : !days.data ? (
        <Skeleton active paragraph={{ rows: 6 }} title={false} />
      ) : (
        <SeriesChart
          series={kind === "hours" ? HOURS : ISSUES}
          points={points}
          label={kind === "hours" ? "Regular, overtime and night differential hours per day" : "Late days, absences and checks' findings per day"}
        />
      )}
    </Card>
  );
}

function BreakdownSection({ filters }: { filters: AnalyticsFilters }) {
  const breakdown = useAnalyticsBreakdown(filters);
  const data = breakdown.data;
  if (breakdown.isError) return <Alert type="error" showIcon title={failure(breakdown.error)} />;
  if (!data)
    return (
      <Card title="What the checks found">
        <Skeleton active paragraph={{ rows: 4 }} title={false} />
      </Card>
    );
  const max = Math.max(1, ...data.anomalies.map((a) => a.count));

  return (
    <div className="grid grid-cols-1 gap-4 lg:grid-cols-3">
      <Card title="What the checks found">
        {data.anomalies.length === 0 ? (
          <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Nothing flagged in this range." />
        ) : (
          <div className="flex flex-col gap-2">
            {data.anomalies.map((a) => (
              <div key={a.key}>
                <div className="flex justify-between text-sm">
                  <Link href={timeLogsLink(filters, { anomalous: "true" })}>{ANOMALY_LABEL[a.key] ?? a.key}</Link>
                  <span className="font-medium">{a.count}</span>
                </div>
                <Progress percent={Math.round((a.count / max) * 100)} showInfo={false} size="small" strokeColor="#f59e0b" />
              </div>
            ))}
            <Link className="text-sm" href={timeLogsLink(filters, { anomalous: "true" })}>
              See these time logs
            </Link>
          </div>
        )}
      </Card>
      <GuardList
        title="Most often late"
        guards={data.topLate}
        empty="Nobody was late in this range."
        detail={(g) => `${g.days} day${g.days === 1 ? "" : "s"} · ${g.minutes} min`}
        filters={filters}
      />
      <GuardList title="Most often absent" guards={data.topAbsent} empty="No absences in this range." detail={(g) => `${g.days} day${g.days === 1 ? "" : "s"}`} filters={filters} />
    </div>
  );
}

/** The site id the server gives days that belong to none of the client's properties. */
const NO_PROPERTY = "00000000-0000-0000-0000-000000000000";

function SitesSection({ filters }: { filters: AnalyticsFilters }) {
  const sites = useAnalyticsSites(filters);
  return (
    <Card title="Properties">
      {sites.isError ? (
        <Alert type="error" showIcon title={failure(sites.error)} />
      ) : (
        <Table<AnalyticsSite>
          rowKey="siteId"
          size="small"
          loading={!sites.data}
          dataSource={sites.data ?? []}
          pagination={false}
          scroll={{ x: "max-content" }}
          locale={{ emptyText: <Empty description="No time logs at any property in this range." /> }}
          columns={[
            { title: "Property", render: (_, s) => (s.siteId === NO_PROPERTY ? s.siteName : <Link href={timeLogsLink({ ...filters, siteId: s.siteId })}>{s.siteName}</Link>) },
            { title: "Day records", align: "right", render: (_, s) => <Change now={s.current.records} before={s.previous.records} goodWhen="up" /> },
            { title: "Regular hrs", align: "right", render: (_, s) => <Change now={s.current.regularHours} before={s.previous.regularHours} goodWhen="up" decimals={1} /> },
            { title: "Overtime hrs", align: "right", render: (_, s) => <Change now={s.current.overtimeHours} before={s.previous.overtimeHours} goodWhen="down" decimals={1} /> },
            { title: "Late days", align: "right", render: (_, s) => <Change now={s.current.late} before={s.previous.late} goodWhen="down" /> },
            { title: "Absences", align: "right", render: (_, s) => <Change now={s.current.absent} before={s.previous.absent} goodWhen="down" /> },
            {
              title: "Actions",
              align: "right",
              fixed: "right",
              render: (_, s) => (s.siteId === NO_PROPERTY ? null : <RowAction title="Time logs" icon={<ClockCircleOutlined />} href={timeLogsLink({ ...filters, siteId: s.siteId })} />),
            },
          ]}
        />
      )}
    </Card>
  );
}

/** Hours worked at each post location, split into regular and overtime; a row opens its property's time logs. */
function PostsSection({ filters }: { filters: AnalyticsFilters }) {
  const router = useRouter();
  const posts = useAnalyticsPosts(filters);
  const worked = (posts.data ?? []).filter((p) => p.current.records > 0);
  return (
    <Card title="Hours per post location" extra={<span className="text-xs text-gray-500">Blue: regular · Amber: overtime</span>}>
      {posts.isError ? (
        <Alert type="error" showIcon title={failure(posts.error)} />
      ) : !posts.data ? (
        <Skeleton active paragraph={{ rows: 3 }} title={false} />
      ) : worked.length === 0 ? (
        <Empty description="No posted time logs at any post location in this range." />
      ) : (
        <BarList
          label="Regular and overtime hours per post location"
          rows={worked.map((p) => ({
            key: `${p.siteId}:${p.postId}`,
            label: `${p.postName} · ${p.siteName}`,
            segments: [
              { value: p.current.regularHours, fill: "fill-sky-500" },
              { value: p.current.overtimeHours, fill: "fill-amber-500" },
            ],
            display: (p.current.regularHours + p.current.overtimeHours).toFixed(1),
          }))}
          onSelect={(key) => {
            const siteId = worked.find((p) => `${p.siteId}:${p.postId}` === key)?.siteId;
            // No property to narrow to: the time logs of every property.
            router.push(timeLogsLink({ ...filters, siteId: siteId === NO_PROPERTY ? undefined : siteId }));
          }}
        />
      )}
    </Card>
  );
}

function RatingsSection({ filters }: { filters: AnalyticsFilters }) {
  const ratings = useAnalyticsRatings(filters);
  return (
    <Card title="Your service ratings">
      {ratings.isError ? (
        <Alert type="error" showIcon title={failure(ratings.error)} />
      ) : !ratings.data ? (
        <Skeleton active paragraph={{ rows: 3 }} title={false} />
      ) : ratings.data.length === 0 ? (
        <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="No ratings in the last six months.">
          <Link href="/ratings">Rate our service</Link>
        </Empty>
      ) : (
        <RatingMonths months={ratings.data} />
      )}
    </Card>
  );
}

/** Ratings per month as stars, with the average and how many there were. */
export function RatingMonths({ months }: { months: { period: string; average: number; count: number }[] }) {
  return (
    <div className="flex flex-col gap-2">
      {months.map((m) => (
        <div key={m.period} className="flex flex-wrap items-center gap-3 text-sm">
          <span className="w-20 font-medium">{dayjs(`${m.period}-01`).format("MMM YYYY")}</span>
          <Rate disabled allowHalf value={Math.round(m.average * 2) / 2} className="text-sm" />
          <span className="text-gray-500">
            {m.average.toFixed(2)} from {m.count} rating{m.count === 1 ? "" : "s"}
          </span>
        </div>
      ))}
    </div>
  );
}

function GuardList({
  title,
  guards,
  empty,
  detail,
  filters,
}: {
  title: string;
  guards: AnalyticsGuard[];
  empty: string;
  detail: (g: AnalyticsGuard) => string;
  filters: AnalyticsFilters;
}) {
  return (
    <Card title={title}>
      {guards.length === 0 ? (
        <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={empty} />
      ) : (
        <ol className="m-0 flex list-none flex-col gap-2 p-0">
          {guards.map((g) => (
            <li key={g.guardId} className="flex items-center justify-between gap-2 text-sm">
              <Link href={guardLink(g.guardId, filters)}>{g.guardName}</Link>
              <span className="text-gray-500">{detail(g)}</span>
            </li>
          ))}
        </ol>
      )}
    </Card>
  );
}

/** A table figure with its change from the range before. */
export function Change({ now, before, goodWhen, decimals = 0 }: { now: number; before: number; goodWhen: "up" | "down"; decimals?: number }) {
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
