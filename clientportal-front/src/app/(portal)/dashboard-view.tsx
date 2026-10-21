"use client";

import { ClockCircleOutlined } from "@ant-design/icons";
import { Alert, Collapse, Empty, Progress, Segmented, Select, Table, Tag } from "antd";
import dayjs from "dayjs";
import Link from "next/link";
import { useState, type ReactNode } from "react";
import { TrendChart } from "@/components/trend-chart";
import { peso } from "@/lib/format";
import { P, can } from "@/lib/permissions";
import { useBalance, useLiveToday, useLiveTrends, useSites } from "@/lib/queries";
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

function Tile({ label, value, tone }: { label: string; value: string | number; tone?: "warn" | "bad" | "good" }) {
  const color = tone === "bad" ? "text-red-600" : tone === "warn" ? "text-amber-600" : tone === "good" ? "text-emerald-600" : "text-gray-900";
  return (
    <div className="rounded-lg border border-gray-100 bg-gray-50 p-3">
      <div className="text-xs text-gray-500">{label}</div>
      <div className={`text-2xl font-semibold ${color}`}>{value}</div>
    </div>
  );
}

function Card({ title, extra, children }: { title: string; extra?: ReactNode; children: ReactNode }) {
  return (
    <section className="rounded-xl bg-white p-4 sm:p-6">
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <h2 className="m-0 mr-auto text-base font-semibold">{title}</h2>
        {extra}
      </div>
      {children}
    </section>
  );
}

function shiftLabel(s: LiveShift) {
  return `${s.postName} · ${s.shiftName}${s.start ? ` (${time(s.start)}–${time(s.end)})` : ""}`;
}

/** The client's home page: who is on the posts right now, what is missing, the latest punches, attendance trends and the account. */
export function DashboardView({ me }: { me: SessionUser }) {
  const [siteId, setSiteId] = useState<string | undefined>();
  const [days, setDays] = useState(30);
  const sites = useSites();
  const today = useLiveToday(siteId);
  const trends = useLiveTrends(days, siteId);
  const showBilling = can(me, P.invoicesView);
  const balance = useBalance(showBilling);

  const data = today.data;
  const tiles = data?.tiles;
  const totals = (trends.data?.points ?? []).reduce(
    (sum, p) => ({ late: sum.late + p.late, absent: sum.absent + p.absent, ut: sum.ut + p.undertimeHours, ot: sum.ot + p.overtimeHours }),
    { late: 0, absent: 0, ut: 0, ot: 0 },
  );
  const rated = (trends.data?.points ?? []).filter((p) => p.attendanceRate !== null);
  const average = rated.length > 0 ? rated.reduce((sum, p) => sum + (p.attendanceRate ?? 0), 0) / rated.length : null;

  return (
    <div className="flex flex-col gap-4">
      <section className="rounded-xl bg-white p-4 sm:p-6">
        <div className="mb-4 flex flex-wrap items-end gap-3">
          <div className="mr-auto">
            <h1 className="m-0 text-xl font-semibold">Welcome, {me.fullName}</h1>
            <div className="text-sm text-gray-500">
              <ClockCircleOutlined /> {data ? `Today, ${dayjs(data.date).format("dddd, MMM D")} · as of ${time(data.asOf)}` : "Loading today…"}
            </div>
          </div>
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
            title="No shifts are planned for today yet."
            description="The required headcount appears here once your security agency sends today's manning. Punches still show in the live log."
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
          <Card title="Required vs on duty">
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
                { title: "", render: (_, r) => (r.short > 0 ? <Tag color="red">{r.short} short</Tag> : <Tag color="green">Covered</Tag>) },
              ]}
            />
          </Card>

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

          <Card
            title="Attendance trend"
            extra={<Segmented value={days} onChange={(v) => setDays(Number(v))} options={[{ label: "7 days", value: 7 }, { label: "30 days", value: 30 }, { label: "90 days", value: 90 }]} />}
          >
            {trends.data ? (
              <>
                <TrendChart points={trends.data.points} />
                <div className="mt-2 flex flex-wrap gap-x-4 gap-y-1 text-xs text-gray-500">
                  <span>Grey: required · Green: present (lighter until the time logs are verified) · Blue line: attendance rate</span>
                </div>
                <div className="mt-3 grid grid-cols-2 gap-3 sm:grid-cols-5">
                  <Tile label="Average attendance" value={percent(average)} />
                  <Tile label="Late arrivals" value={totals.late} />
                  <Tile label="Absences" value={totals.absent} />
                  <Tile label="Undertime hrs" value={totals.ut.toFixed(1)} />
                  <Tile label="Overtime hrs" value={totals.ot.toFixed(1)} />
                </div>
              </>
            ) : (
              <Empty description={trends.isLoading ? "Loading…" : "No attendance yet"} />
            )}
          </Card>
        </div>

        <div className="flex flex-col gap-4">
          {showBilling ? (
            <Card title="Billing" extra={<Link href="/invoices">Invoices</Link>}>
              {balance.data ? (
                <div className="grid grid-cols-2 gap-3">
                  <Tile label="Outstanding" value={peso(balance.data.outstanding)} />
                  <Tile label="Overdue" value={peso(balance.data.overdue)} tone={balance.data.overdue > 0 ? "bad" : undefined} />
                  <Tile label="Paid" value={peso(balance.data.paid)} />
                  <Tile label="Credit" value={peso(balance.data.credit)} />
                </div>
              ) : (
                <Empty description="Loading…" />
              )}
            </Card>
          ) : null}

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

          <Card title="Live log">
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
