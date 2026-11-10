"use client";

import { ClockCircleOutlined } from "@ant-design/icons";
import { Alert, Collapse, DatePicker, Empty, Progress, Segmented, Select, Skeleton, Table, Tag } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import { useState } from "react";
import { Card, Tile } from "@/components/blocks";
import { LazySection } from "@/components/lazy-section";
import { CoverageMatrix, HeadcountChart, type HeadcountRow } from "@/components/headcount-chart";
import { TrendChart } from "@/components/trend-chart";
import { useLiveToday, useLiveTrends, useSites } from "@/lib/queries";
import type { GuardLiveStatus, LiveShift, SessionUser, ShiftPhase } from "@/lib/types";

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

/** Attendance over the last 7, 30 or 90 days. Its own component so its call is made only once it is mounted (scrolled to). */
function TrendCard({ siteId }: { siteId: string | undefined }) {
  const [days, setDays] = useState(30);
  const trends = useLiveTrends(days, siteId);
  const points = trends.data?.points ?? [];
  const totals = points.reduce(
    (sum, p) => ({ late: sum.late + p.late, absent: sum.absent + p.absent, ut: sum.ut + p.undertimeHours, ot: sum.ot + p.overtimeHours }),
    { late: 0, absent: 0, ut: 0, ot: 0 },
  );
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
            <Tile label="Late arrivals" value={totals.late} />
            <Tile label="Absences" value={totals.absent} />
            <Tile label="Undertime hrs" value={totals.ut.toFixed(1)} />
            <Tile label="Overtime hrs" value={totals.ot.toFixed(1)} />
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

  const data = today.data;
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
          <Alert
            className="mb-4"
            type="info"
            showIcon
            title={isToday ? "No shifts are planned for today yet." : "No shifts are planned for this day."}
            description="The required headcount appears here once your security agency sends the manning. Punches still show in the live log."
          />
        ) : null}

        <div className="grid grid-cols-2 gap-3 sm:grid-cols-4 lg:grid-cols-8">
          <Tile label="Required" value={tiles?.required ?? "—"} />
          <Tile label="On duty" value={tiles?.onDuty ?? "—"} tone="good" />
          <Tile label="Clocked in" value={tiles?.present ?? "—"} />
          <Tile label="Late" value={tiles?.late ?? "—"} tone={tiles?.late ? "warn" : undefined} />
          <Tile label="Left early" value={tiles?.undertime ?? "—"} tone={tiles?.undertime ? "warn" : undefined} />
          <Tile label="Not yet in" value={tiles?.notYetIn ?? "—"} />
          <Tile label="Absent" value={tiles?.absent ?? "—"} tone={tiles?.absent ? "bad" : undefined} />
          <Tile
            label="Posts filled"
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
                <HeadcountChart rows={siteRows} ariaLabel="Guards clocked in per site today" />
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
                  { title: "Site", dataIndex: "siteName" },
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
                  { title: "", render: (_, r) => (r.uncovered > 0 ? <Tag color="red">{r.uncovered} not covered</Tag> : <Tag color="green">Covered</Tag>) },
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

          <Card title="Live log" extra={<Tag color="gold">Provisional</Tag>}>
            {(data?.log ?? []).length === 0 ? (
              <Empty description="No punches since yesterday noon" />
            ) : (
              <ul className="m-0 flex list-none flex-col gap-2 p-0">
                {data!.log.map((p) => (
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
                    {dayjs(p.at).isBefore(dayjs(data!.date)) ? <Tag className="ml-auto">Yesterday</Tag> : null}
                  </li>
                ))}
              </ul>
            )}
          </Card>
        </div>
      </div>
    </div>
  );
}
