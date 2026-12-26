"use client";

import { Alert, Empty, Progress, Skeleton, Table, Tag } from "antd";
import dayjs from "dayjs";
import Link from "next/link";
import type { ReactNode } from "react";
import { BarList } from "@/components/bar-list";
import { Card, RateTile, Tile } from "@/components/blocks";
import { CoverageFigure } from "@/components/coverage-figure";
import { LazySection } from "@/components/lazy-section";
import { SeriesChart, type Series } from "@/components/series-chart";
import { type AnalyticsFilters, useCompliance, useCoverage, usePunctuality, useResponsiveness } from "@/lib/queries";
import type { PerformanceCoverage } from "@/lib/types";
import { amount, failure, span, timeLogsLink } from "./analytics-shared";

const COVERAGE: Series[] = [
  { key: "required", label: "Due", fill: "fill-gray-300", swatch: "bg-gray-300" },
  { key: "filled", label: "Filled", fill: "fill-emerald-500", swatch: "bg-emerald-500" },
];

const CONTRACT: Series[] = [
  { key: "required", label: "Required", fill: "fill-gray-300", swatch: "bg-gray-300" },
  { key: "filled", label: "Deployed (regular)", fill: "fill-sky-500", swatch: "bg-sky-500" },
];

const WEEKS: Series[] = [
  { key: "onTime", label: "On-time %", fill: "fill-emerald-500", swatch: "bg-emerald-500" },
  { key: "absent", label: "Absences", fill: "fill-red-500", swatch: "bg-red-500" },
];

/**
 * How the agency performs for the client over the range, against the range before: coverage, punctuality, responsiveness, and compliance
 * and quality. Coverage loads at once; the others when scrolled near.
 */
export function PerformanceTab({ filters }: { filters: AnalyticsFilters }) {
  return (
    <>
      <ContractSection filters={filters} />
      <CoverageSection filters={filters} />
      <LazySection title="Punctuality and attendance" tall>
        <PunctualitySection filters={filters} />
      </LazySection>
      <LazySection title="Responsiveness">
        <ResponsivenessSection filters={filters} />
      </LazySection>
      <LazySection title="Compliance and quality">
        <ComplianceSection filters={filters} />
      </LazySection>
    </>
  );
}

/** Deployed against the contracted number, day by day: the agency's record. It shares the coverage section's call. */
function ContractSection({ filters }: { filters: AnalyticsFilters }) {
  const coverage = useCoverage(filters);
  const days = coverage.data?.contract ?? [];
  const contracted = days.filter((d) => d.required !== null);
  if (!coverage.data) return <Pending title="Contract coverage" error={coverage.isError ? coverage.error : undefined} />;

  const last = days.at(-1);
  const shortDays = contracted.filter((d) => (d.short ?? 0) > 0).length;
  const rate = contracted.length
    ? contracted.reduce((sum, d) => sum + Math.min(1, d.regular / Math.max(1, d.required ?? 1)), 0) / contracted.length
    : null;

  return (
    <Card title="Contract coverage" extra={<span className="text-xs text-gray-500">All properties · {span(filters.from, filters.to)}</span>}>
      {contracted.length === 0 ? (
        <Empty description="No required number of guards is set for your contract." />
      ) : (
        <>
          <div className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-4">
            <Tile label="Average contract filled" value={rate === null ? "—" : `${Math.round(rate * 100)}%`} />
            <Tile label="Days short of contract" value={shortDays} tone={shortDays > 0 ? "bad" : "good"} />
            <Tile label="Latest: short by" value={last?.short ?? "—"} tone={last?.short ? "bad" : "good"} />
            <Tile label="Latest: reliever · augmentation" value={last ? `${last.reliever} · ${last.augmentation}` : "—"} />
          </div>
          <SeriesChart
            series={CONTRACT}
            label="Required and deployed guards per day"
            points={contracted.map((d) => ({
              key: d.date,
              label: dayjs(d.date).format("MMM D"),
              title: `${dayjs(d.date).format("ddd, MMM D")} · reliever ${d.reliever} · augmentation ${d.augmentation}`,
              values: { required: d.required ?? 0, filled: d.regular },
            }))}
          />
        </>
      )}
    </Card>
  );
}

/** A section's frame while it loads or when it fails. */
function Pending({ title, error, rows = 4 }: { title: string; error?: unknown; rows?: number }) {
  return (
    <Card title={title}>{error ? <Alert type="error" showIcon title={failure(error)} /> : <Skeleton active paragraph={{ rows }} title={false} />}</Card>
  );
}

function CoverageSection({ filters }: { filters: AnalyticsFilters }) {
  const coverage = useCoverage(filters);
  const data = coverage.data;
  if (!data) return <Pending title="Coverage of your post locations" error={coverage.error} rows={6} />;

  const points = data.days.map((d) => ({
    label: dayjs(d.date).format("MMM D"),
    title: `${dayjs(d.date).format("ddd, MMM D")}${d.shortShifts > 0 ? ` · ${d.shortShifts} short shift${d.shortShifts === 1 ? "" : "s"}` : ""}`,
    values: { required: d.required, filled: d.filled },
  }));

  return (
    <Card title="Coverage of your post locations" extra={<span className="text-xs text-gray-500">{span(filters.from, filters.to)}</span>}>
      {data.shifts === 0 ? (
        <Empty description="No deployed guard was due in this range. Coverage appears once your agency deploys guards." />
      ) : (
        <>
          <div className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-4">
            <RateTile href={timeLogsLink(filters)} label="Post locations filled" rate={data.fillRate} previous={data.previousFillRate} goodWhen="up" />
            <Tile href={timeLogsLink(filters)} label="Guard-shifts due" value={data.required} />
            <Tile label="Filled" value={data.filled} />
            <Tile href={timeLogsLink(filters)} label="Short-staffed shifts" value={data.shortShifts} tone={data.shortShifts > 0 ? "bad" : "good"} />
          </div>
          <SeriesChart series={COVERAGE} points={points} label="Guards due and filled per day" />
          <SiteCoverageTable sites={data.sites} filters={filters} />
          {(data.posts?.length ?? 0) > 0 ? (
            <div className="mt-4">
              <h3 className="m-0 mb-1 text-sm font-semibold">Coverage by post location</h3>
              <p className="mt-0 mb-2 text-xs text-gray-500">Green: guard-shifts filled · Red: due but not filled</p>
              <BarList
                label="Guard-shifts filled per post location"
                rows={data.posts!.map((p) => ({
                  key: p.postId,
                  label: `${p.postName} · ${p.siteName}`,
                  segments: [
                    { value: p.filled, fill: "fill-emerald-500" },
                    { value: p.required - p.filled, fill: "fill-red-400" },
                  ],
                  display: `${p.filled} / ${p.required}`,
                }))}
              />
            </div>
          ) : null}
        </>
      )}
    </Card>
  );
}

function SiteCoverageTable({ sites, filters }: { sites: PerformanceCoverage["sites"]; filters: AnalyticsFilters }) {
  return (
    <Table<PerformanceCoverage["sites"][number]>
      className="mt-4"
      rowKey="siteId"
      size="small"
      dataSource={sites}
      pagination={false}
      scroll={{ x: "max-content" }}
      columns={[
        {
          title: "Property",
          render: (_, s) => (
            <Link href={timeLogsLink({ ...filters, siteId: s.siteId })} className="font-medium">
              {s.siteName}
            </Link>
          ),
        },
        {
          title: "Filled",
          render: (_, s) => (
            <div className="min-w-40">
              <Progress
                size="small"
                percent={Math.round((s.fillRate ?? 0) * 100)}
                status={s.shortShifts > 0 ? "exception" : "normal"}
                format={() => <CoverageFigure present={s.filled} required={s.required} presentLabel="filled" requiredLabel="due" />}
              />
            </div>
          ),
        },
        { title: "Short shifts", align: "right", render: (_, s) => (s.shortShifts > 0 ? <Tag color="red">{s.shortShifts}</Tag> : 0) },
      ]}
    />
  );
}

function PunctualitySection({ filters }: { filters: AnalyticsFilters }) {
  const punctuality = usePunctuality(filters);
  const data = punctuality.data;
  if (!data) return <Pending title="Punctuality and attendance" error={punctuality.error} rows={6} />;

  const points = data.weeks.map((w) => ({
    label: `Wk ${dayjs(w.weekStart).format("MMM D")}`,
    title: `Week of ${dayjs(w.weekStart).format("MMM D")} · ${w.onTime} of ${w.worked} on time · ${w.lateMinutes} late min`,
    values: { onTime: Math.round((w.onTimeRate ?? 0) * 100), absent: w.absences },
  }));

  return (
    <Card title="Punctuality and attendance">
      <div className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-5">
        <RateTile href={timeLogsLink(filters)} label="On time" rate={data.onTimeRate} previous={data.previousOnTimeRate} goodWhen="up" />
        <RateTile href={timeLogsLink(filters)} label="Absence rate" rate={data.absenceRate} previous={data.previousAbsenceRate} goodWhen="down" />
        <Tile href={timeLogsLink(filters)} label="Days worked" value={data.worked} />
        <Tile label="Average lateness" value={data.averageLateMinutes === null ? "—" : `${data.averageLateMinutes} min`} />
        <Tile href={timeLogsLink(filters)} label="Days with undertime" value={data.undertimeDays} tone={data.undertimeDays > 0 ? "warn" : undefined} />
      </div>
      {points.length === 0 ? (
        <Empty description="No days worked in this range." />
      ) : (
        <SeriesChart series={WEEKS} points={points} label="On-time rate and absences per week" />
      )}
      <Link className="mt-2 inline-block text-sm" href={timeLogsLink(filters)}>
        See the time logs
      </Link>
    </Card>
  );
}

function ResponsivenessSection({ filters }: { filters: AnalyticsFilters }) {
  const responsiveness = useResponsiveness(filters);
  const data = responsiveness.data;
  if (!data) return <Pending title="Responsiveness" error={responsiveness.error} />;

  return (
    <Card title="Responsiveness">
      <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
        <Measure title="Manpower requests" empty={data.requests === 0} emptyText="No requests raised in this range." link="/manpower">
          <Line label="Raised" value={data.requests} />
          <Line label="Waiting for a decision" value={data.pendingRequests} warn={data.pendingRequests > 0} />
          <Line label="Average time to decide" value={amount(data.hoursToDecision, "hrs")} />
          <Line label="Average time to schedule guards" value={amount(data.hoursToSchedule, "hrs")} />
        </Measure>
        <Measure title="Your comments on time logs" empty={data.comments === 0} emptyText="No comments in this range." link={timeLogsLink(filters, { flagged: "true" })}>
          <Line label="Left" value={data.comments} />
          <Line label="Still open" value={data.openComments} warn={data.openComments > 0} />
          <Line label="Average time to resolve" value={amount(data.hoursToResolve, "hrs")} />
        </Measure>
        <Measure title="Time-log periods" empty={data.periods === 0} emptyText="No periods ending in this range were verified." link="/dtr-verification">
          <Line label="Verified" value={data.periods} />
          <Line label="Waiting for your sign-off" value={data.awaitingSignOff} warn={data.awaitingSignOff > 0} />
          <Line label="Days from period end to verified" value={amount(data.daysToVerify, "days")} />
          <Line label="Days from verified to signed off" value={amount(data.daysToSignOff, "days")} />
        </Measure>
      </div>
    </Card>
  );
}

function ComplianceSection({ filters }: { filters: AnalyticsFilters }) {
  const compliance = useCompliance(filters);
  const data = compliance.data;
  if (!data) return <Pending title="Compliance and quality" error={compliance.error} />;

  const documents = [
    { label: "Valid", value: data.valid, color: "#10b981" },
    { label: "Expiring soon", value: data.expiringSoon, color: "#f59e0b" },
    { label: "Expired", value: data.expired, color: "#ef4444" },
    { label: "No expiry", value: data.noExpiry, color: "#9ca3af" },
  ];
  const max = Math.max(1, data.documents);
  const findingsChange = data.findingsPer100 !== null && data.previousFindingsPer100 !== null ? data.findingsPer100 - data.previousFindingsPer100 : null;
  const ratingChange = data.averageRating !== null && data.previousAverageRating !== null ? data.averageRating - data.previousAverageRating : null;

  return (
    <Card title="Compliance and quality">
      <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
        <Measure
          title={`Documents of the ${data.guards} guard${data.guards === 1 ? "" : "s"} who worked`}
          empty={data.documents === 0}
          emptyText="No guard documents on file for them."
          link={data.expired > 0 ? "/documents?status=expired" : "/documents"}
        >
          {documents.map((d) => (
            <div key={d.label}>
              <div className="flex justify-between text-sm">
                <span>{d.label}</span>
                <span className="font-medium">{d.value}</span>
              </div>
              <Progress percent={Math.round((d.value / max) * 100)} showInfo={false} size="small" strokeColor={d.color} />
            </div>
          ))}
          <Line label="Guards with a document to renew" value={data.guardsWithIssues} warn={data.guardsWithIssues > 0} />
        </Measure>
        <Measure title="Checks' findings" empty={false} emptyText="" link={timeLogsLink(filters, { anomalous: "true" })}>
          <Line label="Per 100 day records" value={data.findingsPer100 === null ? "—" : String(data.findingsPer100)} />
          <Line
            label="Before"
            value={data.previousFindingsPer100 === null ? "—" : String(data.previousFindingsPer100)}
            note={findingsChange === null || findingsChange === 0 ? undefined : { text: `${findingsChange > 0 ? "▲" : "▼"} ${Math.abs(findingsChange).toFixed(1)}`, good: findingsChange < 0 }}
          />
          <p className="m-0 text-xs text-gray-500">Missing punches, unapproved overtime, lateness and undertime the checks flagged.</p>
        </Measure>
        <Measure title="Your ratings" empty={data.ratings === 0} emptyText="No ratings for these months." link="/ratings">
          <Line label="Average" value={data.averageRating === null ? "—" : `${data.averageRating.toFixed(2)} / 5`} />
          <Line
            label="Before"
            value={data.previousAverageRating === null ? "—" : `${data.previousAverageRating.toFixed(2)} / 5`}
            note={ratingChange === null || ratingChange === 0 ? undefined : { text: `${ratingChange > 0 ? "▲" : "▼"} ${Math.abs(ratingChange).toFixed(2)}`, good: ratingChange > 0 }}
          />
          <Line label="Ratings" value={data.ratings} />
        </Measure>
      </div>
      <p className="mt-3 mb-0 text-xs text-gray-500">Documents are counted as of today; findings and ratings are for the range and the one before it.</p>
    </Card>
  );
}

function Measure({ title, empty, emptyText, link, children }: { title: string; empty: boolean; emptyText: string; link: string; children: ReactNode }) {
  return (
    <div className="flex flex-col gap-2 rounded-lg border border-gray-100 p-3">
      <h3 className="m-0 text-sm font-semibold">{title}</h3>
      {empty ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={emptyText} /> : children}
      <Link className="mt-auto text-sm" href={link}>
        Open
      </Link>
    </div>
  );
}

function Line({ label, value, warn, note }: { label: string; value: ReactNode; warn?: boolean; note?: { text: string; good: boolean } }) {
  return (
    <div className="flex items-baseline justify-between gap-2 text-sm">
      <span className="text-gray-600">{label}</span>
      <span className={`font-medium ${warn ? "text-amber-600" : ""}`}>
        {value}
        {note ? <span className={`ml-1 text-xs ${note.good ? "text-emerald-600" : "text-red-600"}`}>{note.text}</span> : null}
      </span>
    </div>
  );
}
