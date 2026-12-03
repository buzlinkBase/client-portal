"use client";

import { ClockCircleOutlined, ReloadOutlined, SearchOutlined } from "@ant-design/icons";
import { useQueryClient } from "@tanstack/react-query";
import { Alert, Button, Collapse, DatePicker, Drawer, Empty, Input, Pagination, Progress, Segmented, Select, Skeleton, Table, Tag } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import Link from "next/link";
import { useState } from "react";
import { BillingCard } from "@/components/billing-card";
import { Card, Tile } from "@/components/blocks";
import { LazySection } from "@/components/lazy-section";
import { CoverageMatrix, HeadcountChart, type HeadcountRow } from "@/components/headcount-chart";
import { TrendChart } from "@/components/trend-chart";
import { P, can } from "@/lib/permissions";
import { LIVE_KEY, useLiveToday, useLiveTrends, useSites } from "@/lib/queries";
import type { GuardLiveStatus, LiveGuard, LivePunch, LiveShift, LiveToday, SessionUser, ShiftPhase } from "@/lib/types";
import { guardLink, timeLogsLink } from "./analytics/analytics-shared";

const time = (value: string | null) => (value ? dayjs(value).format("h:mm A") : "—");
const percent = (rate: number | null) => (rate === null ? "—" : `${Math.round(rate * 100)}%`);

const PHASE: Record<ShiftPhase, { label: string; color: string }> = {
  Upcoming: { label: "Upcoming", color: "default" },
  InProgress: { label: "In progress", color: "blue" },
  Ended: { label: "Ended", color: "default" },
};

const GUARD_STATUS: Record<GuardLiveStatus, { label: string; color: string }> = {
  OnDuty: { label: "On duty", color: "green" },
  Late: { label: "Late", color: "orange" },
  Undertime: { label: "Left early", color: "volcano" },
  OffDuty: { label: "Off duty", color: "default" },
};

function shiftLabel(s: LiveShift) {
  return `${s.postName} · ${s.shiftName}${s.start ? ` (${time(s.start)}–${time(s.end)})` : ""}`;
}

type DrillKey = "required" | "onDuty" | "dayOff" | "clockedIn" | "late" | "undertime" | "notYetIn" | "absent" | "fill";

const DRILL_TITLE: Record<DrillKey, string> = {
  required: "Required: shifts and their headcount",
  onDuty: "On duty",
  dayOff: "Day off",
  clockedIn: "Clocked in",
  late: "Late",
  undertime: "Left early",
  notYetIn: "Not yet in",
  absent: "Absent",
  fill: "Shifts short of guards",
};

interface DrillRow {
  key: string;
  name: string;
  detail: string;
  guardId?: string;
  tag?: { label: string; color: string };
}

/** The guards or shifts behind one tile, taken from the figures already loaded: no extra request. */
function drillRows(kind: DrillKey, data: LiveToday): DrillRow[] {
  const fromShifts = (keep: (g: LiveGuard) => boolean): DrillRow[] =>
    data.shifts.flatMap((s) =>
      s.guards.filter(keep).map((g) => ({
        key: `${s.shiftId}-${g.guardId}`,
        name: g.guardName,
        guardId: g.guardId,
        detail: `${shiftLabel(s)} · ${s.siteName} · in ${time(g.in)}${g.out ? `, out ${time(g.out)}` : ""}`,
        tag: { label: GUARD_STATUS[g.status].label, color: GUARD_STATUS[g.status].color },
      })),
    );
  const shiftRowsOf = (keep: (s: LiveShift) => boolean): DrillRow[] =>
    data.shifts.filter(keep).map((s) => ({
      key: s.shiftId,
      name: shiftLabel(s),
      detail: s.siteName,
      tag: { label: `${s.present} / ${s.required}`, color: s.short > 0 ? "red" : "green" },
    }));
  const missing = (absent: boolean): DrillRow[] =>
    data.missing
      .filter((m) => m.absent === absent)
      .map((m) => ({ key: `${m.guardId}-${m.postId}`, name: m.guardName, guardId: m.guardId, detail: `${m.postName} · ${m.siteName}${m.role !== "Regular" ? ` · ${m.role}` : ""}` }));

  switch (kind) {
    case "required":
      return shiftRowsOf(() => true);
    case "fill":
      return shiftRowsOf((s) => s.short > 0);
    case "onDuty":
      return fromShifts((g) => g.status === "OnDuty");
    case "clockedIn":
      return fromShifts(() => true);
    case "late":
      return fromShifts((g) => g.status === "Late" || g.lateMinutes > 0);
    case "undertime":
      return fromShifts((g) => g.status === "Undertime" || g.undertimeMinutes > 0);
    case "notYetIn":
      return missing(false);
    case "absent":
      return missing(true);
    case "dayOff":
      return data.restDay.map((g) => ({ key: `${g.guardId}-${g.postId}`, name: g.guardName, guardId: g.guardId, detail: `${g.postName} · ${g.siteName}${g.role !== "Regular" ? ` · ${g.role}` : ""}` }));
  }
}

/** The list behind a tile. Each guard opens their analytics page; the footer opens the day's time logs. */
function DrillDrawer({ kind, data, siteId, onClose }: { kind: DrillKey | null; data: LiveToday | undefined; siteId: string | undefined; onClose: () => void }) {
  const rows = kind && data ? drillRows(kind, data) : [];
  const day = (data?.date ?? dayjs().format("YYYY-MM-DD")).slice(0, 10);
  const filters = { from: day, to: day, siteId };
  return (
    <Drawer open={kind !== null} onClose={onClose} title={kind ? `${DRILL_TITLE[kind]} · ${dayjs(day).format("MMM D, YYYY")}` : ""}>
      {rows.length === 0 ? (
        <Empty description="Nobody to show for this figure" />
      ) : (
        <ul className="m-0 flex list-none flex-col gap-3 p-0">
          {rows.map((r) => (
            <li key={r.key} className="flex items-start gap-2 border-b border-gray-100 pb-3">
              <div className="min-w-0">
                {r.guardId ? (
                  <Link className="font-medium" href={guardLink(r.guardId, filters)}>
                    {r.name}
                  </Link>
                ) : (
                  <span className="font-medium">{r.name}</span>
                )}
                <div className="text-xs text-gray-500">{r.detail}</div>
              </div>
              {r.tag ? (
                <Tag className="ml-auto" color={r.tag.color}>
                  {r.tag.label}
                </Tag>
              ) : null}
            </li>
          ))}
        </ul>
      )}
      <div className="mt-4">
        <Link href={timeLogsLink(filters)}>Open this day in time logs</Link>
      </div>
    </Drawer>
  );
}

/** Attendance over the last 7, 30 or 90 days. Its own component so its call is made only once it is mounted (scrolled to). */
function TrendCard({ siteId }: { siteId: string | undefined }) {
  const [days, setDays] = useState(30);
  const trends = useLiveTrends(days, siteId);
  const points = trends.data?.points ?? [];
  const totals = points.reduce(
    (sum, p) => ({ late: sum.late + p.late, absent: sum.absent + p.absent, ut: sum.ut + p.undertimeHours, ot: sum.ot + p.overtimeHours }),
    { late: 0, absent: 0, ut: 0, ot: 0 },
  );
  const logs = timeLogsLink({ from: dayjs().subtract(days - 1, "day").format("YYYY-MM-DD"), to: dayjs().format("YYYY-MM-DD"), siteId });
  const rated = points.filter((p) => p.attendanceRate !== null);
  const average = rated.length > 0 ? rated.reduce((sum, p) => sum + (p.attendanceRate ?? 0), 0) / rated.length : null;

  return (
    <Card
      title="Attendance trend"
      extra={<Segmented value={days} onChange={(v) => setDays(Number(v))} options={[{ label: "7 days", value: 7 }, { label: "30 days", value: 30 }, { label: "90 days", value: 90 }]} />}
    >
      {trends.data ? (
        <>
          <TrendChart points={trends.data.points} />
          <div className="mt-2 flex flex-wrap gap-x-4 gap-y-1 text-xs text-gray-500">
            <span>Grey: required · Green: present (lighter: provisional, from punches, until the time logs are posted) · Blue line: attendance rate</span>
          </div>
          <div className="mt-3 grid grid-cols-2 gap-3 sm:grid-cols-5">
            <Tile label="Average attendance" value={percent(average)} />
            <Tile label="Late arrivals" href={logs} value={totals.late} />
            <Tile label="Absences" href={logs} value={totals.absent} />
            <Tile label="Undertime hrs" href={logs} value={totals.ut.toFixed(1)} />
            <Tile label="Overtime hrs" href={logs} value={totals.ot.toFixed(1)} />
          </div>
        </>
      ) : trends.isLoading ? (
        <Skeleton active paragraph={{ rows: 6 }} title={false} />
      ) : (
        <Empty description="No attendance yet" />
      )}
    </Card>
  );
}

/**
 * The client's home page: who is on the posts right now, what is missing, the latest punches, and attendance trends. Today's figures load
 * at once; the trend (its own, heavier call) and the long tables below the fold load only when scrolled to.
 */
export function DashboardView({ me }: { me: SessionUser }) {
  const [siteId, setSiteId] = useState<string | undefined>();
  const sites = useSites();
  const [date, setDate] = useState<Dayjs>(() => dayjs());
  const isToday = date.isSame(dayjs(), "day");
  // Today is left to the server (which also keeps it live); another day is asked for by its date.
  const today = useLiveToday(siteId, isToday ? undefined : date.format("YYYY-MM-DD"));
  const queryClient = useQueryClient();
  const [drill, setDrill] = useState<DrillKey | null>(null);

  const data = today.data;
  const day = (data?.date ?? dayjs().format("YYYY-MM-DD")).slice(0, 10);
  const tiles = data?.tiles;

  // Chart data, derived from today's per-site-per-shift rows.
  const siteShifts = data?.bySiteShift ?? [];
  const byShift = new Map<string, HeadcountRow>();
  const cells = new Map<string, { present: number; required: number }>();
  for (const r of siteShifts) {
    const row = byShift.get(r.shiftName) ?? { key: r.shiftName, label: r.shiftName, required: 0, present: 0, notYetIn: 0, absent: 0, late: 0, undertime: 0 };
    row.required += r.required;
    row.present += r.present;
    row.notYetIn += r.notYetIn;
    row.absent += r.absent;
    row.late += r.late;
    row.undertime += r.undertime;
    byShift.set(r.shiftName, row);
    cells.set(`${r.siteId}|${r.shiftName}`, { present: r.present, required: r.required });
  }
  const shiftRows = [...byShift.values()];
  const shiftNames = shiftRows.map((r) => r.label);
  const siteRows: HeadcountRow[] = (data?.bySite ?? []).map((s) => ({
    key: s.siteId,
    label: s.siteName,
    required: s.tiles.required,
    present: s.tiles.present,
    notYetIn: s.tiles.notYetIn,
    absent: s.tiles.absent,
    late: s.tiles.late,
    undertime: s.tiles.undertime,
  }));
  const siteList = (data?.bySite ?? []).map((s) => ({ id: s.siteId, name: s.siteName }));

  return (
    <div className="flex flex-col gap-4">
      <section className="rounded-xl bg-white p-4 sm:p-6">
        <div className="mb-4 flex flex-wrap items-end gap-3">
          <div className="mr-auto">
            <h1 className="m-0 text-xl font-semibold">Welcome, {me.fullName}</h1>
            <div className="text-sm text-gray-500">
              <ClockCircleOutlined /> {data ? `${isToday ? "Today, " : ""}${dayjs(data.date).format("dddd, MMM D, YYYY")}${isToday ? ` · as of ${time(data.asOf)}` : ""}` : "Loading today…"}
            </div>
            <div className="mt-1 text-xs text-gray-500">
              <Tag color="gold" className="mr-1">
                Provisional
              </Tag>
              Live figures come from punches as they happen. They become final once your agency posts the time logs, after schedules and adjustments.
            </div>
          </div>
          <Button
            icon={<ReloadOutlined />}
            loading={today.isFetching}
            onClick={() => void queryClient.invalidateQueries({ queryKey: LIVE_KEY })}
          >
            Refresh
          </Button>
          <DatePicker
            allowClear={false}
            className="w-full sm:w-44"
            value={date}
            onChange={(value) => setDate(value ?? dayjs())}
            format="MMM D, YYYY"
            aria-label="Date"
          />
          <Select
            allowClear
            placeholder="All sites"
            className="w-full sm:w-56"
            value={siteId}
            onChange={setSiteId}
            loading={sites.isLoading}
            options={(sites.data ?? []).map((s) => ({ value: s.id, label: s.name }))}
          />
        </div>

        {data && !data.hasPlan ? (
          <div className="mb-4">
            <Alert
              type="info"
              showIcon
              title={isToday ? "No shifts are planned for today yet." : "No shifts are planned for this day."}
              description="The required headcount appears here once your security agency schedules guards for this day. Punches still show in the live log."
            />
          </div>
        ) : null}

        <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-9">
          <Tile hint="Guards required for the day: the number your security agency set for you or for the site, else the guards scheduled on the day's shifts." label="Required" onClick={() => setDrill("required")} value={tiles?.required ?? "—"} />
          <Tile hint="Guards clocked in whose shift is still running and who have not clocked out." label="On duty" onClick={() => setDrill("onDuty")} value={tiles?.onDuty ?? "—"} tone="good" />
          <Tile hint="Guards deployed to your posts whose schedule gives them a rest day today." label="Day off" onClick={() => setDrill("dayOff")} value={data?.restDay?.length ?? 0} />
          <Tile hint="Guards with a punch matched to a shift today, counted per shift. It can exceed Required when more guards are deployed than the contract calls for." label="Clocked in" onClick={() => setDrill("clockedIn")} value={tiles?.present ?? "—"} />
          <Tile hint="Clocked in after the shift start plus the grace period." label="Late" onClick={() => setDrill("late")} value={tiles?.late ?? "—"} tone={tiles?.late ? "warn" : undefined} />
          <Tile hint="Clocked out before the shift end, beyond the grace period." label="Left early" onClick={() => setDrill("undertime")} value={tiles?.undertime ?? "—"} tone={tiles?.undertime ? "warn" : undefined} />
          <Tile hint="Required guards who have not clocked in yet, before the absent cut-off." label="Not yet in" onClick={() => setDrill("notYetIn")} value={tiles?.notYetIn ?? "—"} />
          <Tile hint="Required guards still missing after the absent cut-off, or when the shift has ended." label="Absent" onClick={() => setDrill("absent")} value={tiles?.absent ?? "—"} tone={tiles?.absent ? "bad" : undefined} />
          <Tile
            hint="Of the shifts that have started, the share of required guards who clocked in. Extra guards beyond Required do not raise it above 100%."
            label="Posts filled"
            onClick={() => setDrill("fill")}
            value={percent(tiles?.fillRate ?? null)}
            tone={tiles?.fillRate === null || tiles?.fillRate === undefined ? undefined : tiles.fillRate >= 1 ? "good" : "bad"}
          />
        </div>
      </section>

      <div className="grid grid-cols-1 gap-4 xl:grid-cols-3">
        <div className="flex flex-col gap-4 xl:col-span-2">
          <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
            <Card title="Guards per shift">
              {shiftRows.length === 0 ? (
                <Empty description="No shifts today" />
              ) : (
                <HeadcountChart rows={shiftRows} ariaLabel="Guards clocked in per shift today" />
              )}
            </Card>
            <Card title="Guards per site">
              {siteRows.length === 0 ? (
                <Empty description="No shifts today" />
              ) : (
                <HeadcountChart rows={siteRows} ariaLabel="Guards clocked in per site today" onSelect={setSiteId} />
              )}
            </Card>
          </div>

          {siteList.length > 1 && shiftNames.length > 0 ? (
            <Card title="Coverage by site and shift">
              <CoverageMatrix sites={siteList} shifts={shiftNames} cells={cells} />
            </Card>
          ) : null}

          <LazySection title="Attendance by site">
            <Card title="Attendance by site">
              <Table
                rowKey="siteId"
                size="small"
                pagination={false}
                loading={today.isLoading}
                dataSource={data?.bySite ?? []}
                scroll={{ x: "max-content" }}
                locale={{ emptyText: <Empty description="No shifts today" /> }}
                columns={[
                  {
                    title: "Site",
                    render: (_, r) => (
                      <Button type="link" className="p-0" onClick={() => setSiteId(r.siteId)}>
                        {r.siteName}
                      </Button>
                    ),
                  },
                  {
                    title: "Present",
                    render: (_, r) => (
                      <div className="min-w-40">
                        <Progress
                          size="small"
                          percent={r.tiles.required > 0 ? Math.min(100, Math.round((r.tiles.present / r.tiles.required) * 100)) : 100}
                          status={r.tiles.short > 0 ? "exception" : "normal"}
                          format={() => `${r.tiles.present} / ${r.tiles.required}`}
                        />
                      </div>
                    ),
                  },
                  { title: "Late", align: "right", render: (_, r) => (r.tiles.late > 0 ? <span className="text-amber-600">{r.tiles.late}</span> : 0) },
                  { title: "Left early", align: "right", render: (_, r) => (r.tiles.undertime > 0 ? <span className="text-amber-600">{r.tiles.undertime}</span> : 0) },
                  { title: "Not yet in", align: "right", dataIndex: ["tiles", "notYetIn"] },
                  { title: "Absent", align: "right", render: (_, r) => (r.tiles.absent > 0 ? <span className="font-medium text-red-600">{r.tiles.absent}</span> : 0) },
                  {
                    title: "",
                    render: (_, r) =>
                      r.uncovered > 0 ? <Tag color="red">{r.uncovered} not covered</Tag> : r.tiles.short > 0 ? <Tag color="red">{r.tiles.short} short</Tag> : <Tag color="green">Covered</Tag>,
                  },
                  { title: "", render: (_, r) => <Link href={timeLogsLink({ from: day, to: day, siteId: r.siteId })}>Time logs</Link> },
                ]}
              />
            </Card>
          </LazySection>

          <LazySection title="By site and shift">
            <Card title="By site and shift">
              <Table
                rowKey={(r) => `${r.siteId}-${r.shiftName}`}
                size="small"
                pagination={false}
                loading={today.isLoading}
                dataSource={data?.bySiteShift ?? []}
                scroll={{ x: "max-content" }}
                locale={{ emptyText: <Empty description="No shifts today" /> }}
                columns={[
                  { title: "Site", dataIndex: "siteName" },
                  { title: "Shift", dataIndex: "shiftName" },
                  {
                    title: "Clocked in",
                    render: (_, r) => (
                      <div className="min-w-40">
                        <Progress
                          size="small"
                          percent={r.required > 0 ? Math.min(100, Math.round((r.present / r.required) * 100)) : 100}
                          status={r.short > 0 ? "exception" : "normal"}
                          format={() => `${r.present} / ${r.required}`}
                        />
                      </div>
                    ),
                  },
                  { title: "On duty", dataIndex: "onDuty", align: "right" },
                  { title: "Late", dataIndex: "late", align: "right" },
                  { title: "Left early", dataIndex: "undertime", align: "right" },
                  { title: "Absent", dataIndex: "absent", align: "right" },
                  { title: "", render: (_, r) => (r.short > 0 ? <Tag color="red">{r.short} short</Tag> : <Tag color="green">Covered</Tag>) },
                ]}
              />
            </Card>
          </LazySection>

          <LazySection title="Shifts today">
            <Card title="Shifts today">
              {(data?.shifts ?? []).length === 0 ? (
                <Empty description="No shifts today" />
              ) : (
                <Collapse
                  size="small"
                  items={(data?.shifts ?? []).map((s) => ({
                    key: s.shiftId,
                    label: (
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="font-medium">{shiftLabel(s)}</span>
                        <span className="text-xs text-gray-500">{s.siteName}</span>
                        <Tag color={PHASE[s.phase].color}>{PHASE[s.phase].label}</Tag>
                        <span className="ml-auto text-sm">
                          {s.present} / {s.required}
                        </span>
                        {s.short > 0 ? <Tag color="red">{s.short} short</Tag> : null}
                        {s.notYetIn > 0 && s.short === 0 ? <Tag>{s.notYetIn} not yet in</Tag> : null}
                      </div>
                    ),
                    children:
                      s.guards.length === 0 ? (
                        <Empty description="Nobody has clocked in for this shift" />
                      ) : (
                        <Table
                          rowKey="guardId"
                          size="small"
                          pagination={false}
                          dataSource={s.guards}
                          scroll={{ x: "max-content" }}
                          columns={[
                            { title: "Guard", dataIndex: "guardName" },
                            { title: "Role", render: (_, g) => g.role ?? <span className="text-gray-400">Not deployed here</span> },
                            { title: "In", render: (_, g) => time(g.in) },
                            { title: "Out", render: (_, g) => time(g.out) },
                            {
                              title: "Status",
                              render: (_, g) => (
                                <div className="flex flex-wrap gap-1">
                                  <Tag color={GUARD_STATUS[g.status].color}>{GUARD_STATUS[g.status].label}</Tag>
                                  {g.lateMinutes > 0 && g.status !== "Late" ? <Tag color="orange">{g.lateMinutes}m late</Tag> : null}
                                  {g.status === "Late" ? <span className="text-xs text-gray-500">{g.lateMinutes}m</span> : null}
                                </div>
                              ),
                            },
                          ]}
                        />
                      ),
                  }))}
                />
              )}
            </Card>
          </LazySection>

          <LazySection title="Attendance trend" tall>
            <TrendCard siteId={siteId} />
          </LazySection>
        </div>

        <div className="flex flex-col gap-4">
          {can(me, P.invoicesView) ? <BillingCard /> : null}
          <Card title="Missing from their post">
            {(data?.missing ?? []).length === 0 ? (
              <Empty description="Everyone deployed is accounted for" />
            ) : (
              <ul className="m-0 flex list-none flex-col gap-2 p-0">
                {data!.missing.map((m) => (
                  <li key={`${m.guardId}-${m.postId}`} className="flex flex-wrap items-center gap-2 border-b border-gray-100 pb-2">
                    <span className="font-medium">{m.guardName}</span>
                    <span className="text-xs text-gray-500">
                      {m.postName} · {m.siteName}
                      {m.role !== "Regular" ? ` · ${m.role}` : ""}
                    </span>
                    <Tag className="ml-auto" color={m.absent ? "red" : "default"}>
                      {m.absent ? "Absent" : "Not yet in"}
                    </Tag>
                  </li>
                ))}
              </ul>
            )}
          </Card>

          <Card title="Off duty (rest day)" extra={<Tag>{data?.restDay?.length ?? 0}</Tag>}>
            {(data?.restDay ?? []).length === 0 ? (
              <Empty description="No deployed guards on a rest day" />
            ) : (
              <ul className="m-0 flex list-none flex-col gap-2 p-0">
                {data!.restDay.map((g) => (
                  <li key={`${g.guardId}-${g.postId}`} className="flex flex-wrap items-center gap-2 border-b border-gray-100 pb-2">
                    <span className="font-medium">{g.guardName}</span>
                    <span className="text-xs text-gray-500">
                      {g.postName} · {g.siteName}
                      {g.role !== "Regular" ? ` · ${g.role}` : ""}
                    </span>
                    <Tag className="ml-auto">Rest day</Tag>
                  </li>
                ))}
              </ul>
            )}
          </Card>

          <Card title="Live log" extra={<Tag color="gold">Provisional</Tag>}>
            <LiveLog log={data?.log ?? []} date={data?.date} />
          </Card>
        </div>
      </div>
      <DrillDrawer kind={drill} data={data} siteId={siteId} onClose={() => setDrill(null)} />
    </div>
  );
}

const LOG_PAGE_SIZE = 10;

/** The day's punches, newest first: searchable by guard, post, site or device, and paged so a busy day stays short. */
function LiveLog({ log, date }: { log: LivePunch[]; date?: string }) {
  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);

  const term = search.trim().toLowerCase();
  const rows = term
    ? log.filter((p) => [p.guardName, p.postName, p.siteName, p.device].some((v) => v?.toLowerCase().includes(term)))
    : log;
  const pageCount = Math.max(1, Math.ceil(rows.length / LOG_PAGE_SIZE));
  const current = Math.min(page, pageCount);
  const visible = rows.slice((current - 1) * LOG_PAGE_SIZE, current * LOG_PAGE_SIZE);

  if (log.length === 0) return <Empty description="No punches since yesterday noon" />;

  return (
    <div className="flex flex-col gap-3">
      <Input
        allowClear
        prefix={<SearchOutlined />}
        placeholder="Search guard, post, site or device"
        value={search}
        onChange={(e) => {
          setSearch(e.target.value);
          setPage(1);
        }}
      />
      {rows.length === 0 ? (
        <Empty description="No punches match your search" />
      ) : (
        <ul className="m-0 flex list-none flex-col gap-2 p-0">
          {visible.map((p) => (
            <li key={p.id} className="flex items-start gap-3 border-b border-gray-100 pb-2">
              <span className="w-16 shrink-0 font-mono text-sm">{dayjs(p.at).format("HH:mm")}</span>
              <span className="min-w-0">
                <span className="block font-medium">{p.guardName}</span>
                <span className="block truncate text-xs text-gray-500">
                  {p.postName ? `${p.postName} · ` : ""}
                  {p.siteName}
                  {p.device ? ` · ${p.device}` : ""}
                </span>
              </span>
              {date && dayjs(p.at).isBefore(dayjs(date)) ? <Tag className="ml-auto">Yesterday</Tag> : null}
            </li>
          ))}
        </ul>
      )}
      {rows.length > LOG_PAGE_SIZE ? (
        <Pagination size="small" align="center" simple current={current} pageSize={LOG_PAGE_SIZE} total={rows.length} showSizeChanger={false} onChange={setPage} />
      ) : null}
    </div>
  );
}
