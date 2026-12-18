"use client";

import { CheckCircleOutlined, ClearOutlined, DownloadOutlined, EyeOutlined, FilePdfOutlined, FlagOutlined, SearchOutlined, WarningOutlined } from "@ant-design/icons";
import { Alert, App, Button, Checkbox, Empty, Input, Modal, Segmented, Select, Table, Tag } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { guardLink } from "../analytics/analytics-shared";
import { useEffect, useMemo, useState } from "react";
import { PageHeader } from "@/components/page-header";
import { P, can } from "@/lib/permissions";
import { useAddFlag, useDtr, useHeadcount, usePeriods, useSignOff, useSites } from "@/lib/queries";
import type { DtrPeriod, DtrRow, DtrStatus, SessionUser } from "@/lib/types";
import { RowAction } from "@/components/row-action";
import { MobileRangePicker } from "@/components/mobile-range-picker";
import { PostingNotice } from "@/components/posting-notice";
import { PeriodSummaryModal, periodSummaryPdfUrl } from "@/components/period-summary-modal";
import { TimeLogsGrid } from "./time-logs-grid";

const DATE = "YYYY-MM-DD";
const PAGE_SIZE = 50;

const ANOMALY_LABEL: Record<string, string> = {
  MissingTimeOut: "Missing time-out",
  MissingTimeIn: "Missing time-in",
  UnapprovedOvertime: "Unapproved OT",
  Tardiness: "Late",
  Undertime: "Undertime",
};

const STATUS_COLOR = { Pending: "default", Verified: "blue", SignedOff: "green" } as const;
const STATUS_LABEL = { Pending: "Not yet verified", Verified: "Verified", SignedOff: "Signed off" } as const;

type Preset = "today" | "yesterday" | "week" | "month" | "lastMonth";

const PRESETS: { label: string; value: Preset }[] = [
  { label: "Today", value: "today" },
  { label: "Yesterday", value: "yesterday" },
  { label: "Last 7 days", value: "week" },
  { label: "This month", value: "month" },
  { label: "Last month", value: "lastMonth" },
];

function presetRange(preset: Preset): [Dayjs, Dayjs] {
  const today = dayjs();
  switch (preset) {
    case "today":
      return [today, today];
    case "yesterday":
      return [today.subtract(1, "day"), today.subtract(1, "day")];
    case "week":
      return [today.subtract(6, "day"), today];
    case "month":
      return [today.startOf("month"), today];
    case "lastMonth":
      return [today.subtract(1, "month").startOf("month"), today.subtract(1, "month").endOf("month")];
  }
}

/** The preset a range equals, so the quick buttons light up only when they describe what is shown. */
function matchPreset(range: [Dayjs, Dayjs]): Preset | undefined {
  return PRESETS.find((p) => {
    const [from, to] = presetRange(p.value);
    return from.isSame(range[0], "day") && to.isSame(range[1], "day");
  })?.value;
}

/** Follows a typed value after a short pause, so a search runs as you type without a request per keystroke. */
function useDebounced<T>(value: T, ms = 400): T {
  const [settled, setSettled] = useState(value);
  useEffect(() => {
    const id = setTimeout(() => setSettled(value), ms);
    return () => clearTimeout(id);
  }, [value, ms]);
  return settled;
}

const time = (value: string | null) => (value ? dayjs(value).format("HH:mm") : "—");
const hours = (n: number) => (n ? n.toFixed(2) : "—");

const DAY_TYPE_LABEL: Record<string, string> = {
  RestDay: "Rest day",
  Legal: "Legal holiday",
  Special: "Special holiday",
  DoubleLegal: "Double holiday",
  RestLegal: "Rest day + legal holiday",
  RestSpecial: "Rest day + special holiday",
  RestDoubleLegal: "Rest day + double holiday",
};

type DayTag = { label: string; color: string; title?: string };

/** Why a day is special: its day type, an absence or leave, and a reliever or augmentation deployment. Ordinary days have none. */
function dayTags(r: DtrRow): DayTag[] {
  const tags: DayTag[] = [];
  if (r.absent) tags.push({ label: "Absent", color: "red" });
  if (r.leaveHours > 0) tags.push({ label: r.leaveType ?? "Leave", color: "gold", title: `${r.leaveHours.toFixed(2)} hrs` });
  const dayType = DAY_TYPE_LABEL[r.dayType];
  if (dayType) tags.push({ label: dayType, color: r.dayType === "RestDay" ? "default" : "magenta" });
  if (r.deploymentRole && r.deploymentRole !== "Regular") tags.push({ label: r.deploymentRole, color: "cyan", title: r.eventTag ?? undefined });
  return tags;
}

export function TimeLogsView({ me }: { me: SessionUser }) {
  const { message, modal } = App.useApp();
  // A link from elsewhere (analytics, a notification) can open the page already filtered; after that the filters are the page's own.
  const linked = useSearchParams();
  const [range, setRange] = useState<[Dayjs, Dayjs]>(() => linkedRange(linked.get("from"), linked.get("to")));
  const [siteId, setSiteId] = useState<string | undefined>(() => linked.get("siteId") ?? undefined);
  const [guardText, setGuardText] = useState(() => linked.get("guard") ?? "");
  const [shiftText, setShiftText] = useState("");
  const guard = useDebounced(guardText.trim());
  const shift = useDebounced(shiftText.trim());
  const [status, setStatus] = useState<DtrStatus | undefined>(() => {
    const value = linked.get("status");
    return value && value in STATUS_LABEL ? (value as DtrStatus) : undefined;
  });
  const [flaggedOnly, setFlaggedOnly] = useState(() => linked.get("flagged") === "true");
  const [anomalousOnly, setAnomalousOnly] = useState(() => linked.get("anomalous") === "true");
  const [page, setPage] = useState(1);
  const [flagging, setFlagging] = useState<DtrRow | null>(null);
  const [comment, setComment] = useState("");
  const [viewingId, setViewingId] = useState<string | null>(null);
  // The list of days, or the grid of guards by day (like the agency's DTR grid).
  const [view, setView] = useState<"list" | "grid">("grid");
  const [exporting, setExporting] = useState(false);

  const preset = matchPreset(range);
  const filtered = !!siteId || !!guardText || !!shiftText || !!status || flaggedOnly || anomalousOnly;
  const clearFilters = () => {
    setSiteId(undefined);
    setGuardText("");
    setShiftText("");
    setStatus(undefined);
    setFlaggedOnly(false);
    setAnomalousOnly(false);
    setPage(1);
  };

  const from = range[0].format(DATE);
  const to = range[1].format(DATE);
  const sites = useSites();
  const rowFilters = {
    status,
    flagged: flaggedOnly ? ("true" as const) : undefined,
    anomalous: anomalousOnly ? ("true" as const) : undefined,
  };
  const logs = useDtr({ from, to, siteId, guard: guard || undefined, shift: shift || undefined, ...rowFilters, page, pageSize: PAGE_SIZE });
  const headcount = useHeadcount({ from, to, siteId });
  const periods = usePeriods();
  const signOff = useSignOff();
  const addFlag = useAddFlag();

  const short = useMemo(() => (headcount.data ?? []).filter((h) => h.status === "Short"), [headcount.data]);
  const awaiting = useMemo(() => (periods.data ?? []).filter((p) => p.status === "Verified"), [periods.data]);
  // Looked up from the list, so the open summary follows a sign-off as it happens.
  const viewing = useMemo(() => (periods.data ?? []).find((p) => p.id === viewingId) ?? null, [periods.data, viewingId]);
  const canSignOff = can(me, P.timeLogsSignoff);
  const canReview = can(me, P.timeLogsReview);

  const fail = (e: unknown) => message.error(e instanceof Error ? e.message : "The request failed.");

  function confirmSignOff(period: DtrPeriod) {
    modal.confirm({
      title: "Sign off this period?",
      content: `You confirm the verified time logs from ${period.from} to ${period.to}. They will be used for billing and can no longer be reopened.`,
      okText: "Sign off",
      onOk: async () => {
        try {
          await signOff.mutateAsync(period.id);
          message.success("Period signed off.");
        } catch (e) {
          fail(e);
        }
      },
    });
  }

  async function submitFlag() {
    if (!flagging) return;
    try {
      await addFlag.mutateAsync({ id: flagging.id, comment });
      message.success("Your comment was sent to the agency.");
      setFlagging(null);
      setComment("");
    } catch (e) {
      fail(e);
    }
  }

  const exportUrl = `/api/export/time-logs?${new URLSearchParams({
    from,
    to,
    ...(siteId ? { siteId } : {}),
    ...(guard ? { guard } : {}),
    ...(shift ? { shift } : {}),
    ...(rowFilters.status ? { status: rowFilters.status } : {}),
    ...(rowFilters.flagged ? { flagged: rowFilters.flagged } : {}),
    ...(rowFilters.anomalous ? { anomalous: rowFilters.anomalous } : {}),
  })}`;
  /** Downloads through the app so a refusal (a period that is not released yet) shows as a message, not as a page of JSON. */
  async function exportCsv() {
    setExporting(true);
    try {
      const response = await fetch(exportUrl);
      if (!response.ok) {
        const body = (await response.json().catch(() => null)) as { error?: string } | null;
        throw new Error(body?.error ?? "The export failed.");
      }
      const blob = await response.blob();
      const named = /filename="?([^";]+)"?/i.exec(response.headers.get("content-disposition") ?? "")?.[1];
      const link = document.createElement("a");
      link.href = URL.createObjectURL(blob);
      link.download = named ?? "time-logs.csv";
      link.click();
      URL.revokeObjectURL(link.href);
    } catch (e) {
      fail(e);
    } finally {
      setExporting(false);
    }
  }

  const headcountExportUrl = `/api/export/headcount?${new URLSearchParams({ from, to, ...(siteId ? { siteId } : {}) })}`;
  const rangeText =range[0].isSame(range[1], "day") ? range[0].format("MMM D, YYYY") : `${range[0].format("MMM D")} – ${range[1].format("MMM D, YYYY")}`;

  return (
    <div className="flex flex-col gap-4">
      {awaiting.map((p) => (
        <Alert
          key={p.id}
          type="info"
          showIcon
          title={
            p.signOffRequired
              ? `Time logs from ${p.from} to ${p.to} were verified by ${p.verifiedBy} and are waiting for your sign-off. They can be billed once you sign off.`
              : `Time logs from ${p.from} to ${p.to} were verified by ${p.verifiedBy}. Please review them and sign off if they are correct; billing does not wait for your sign-off.`
          }
          action={
            <div className="flex flex-wrap gap-2">
              <Button size="small" icon={<EyeOutlined />} onClick={() => setViewingId(p.id)}>
                View summary
              </Button>
              {canSignOff ? (
                <Button size="small" type="primary" icon={<CheckCircleOutlined />} onClick={() => confirmSignOff(p)}>
                  Review &amp; sign off
                </Button>
              ) : null}
            </div>
          }
        />
      ))}

      {short.length > 0 ? (
        <Alert
          type="warning"
          showIcon
          icon={<WarningOutlined />}
          title={`${short.length} short-staffed post location${short.length === 1 ? "" : "s"} in this range`}
          description={short.slice(0, 5).map((h) => `${h.workDate} · ${h.postName} (${h.shiftName}): ${h.actual} of ${h.required} due`).join("  |  ") + (short.length > 5 ? "  …" : "")}
        />
      ) : null}

      <PostingNotice from={from} to={to} />

      <div className="cp-card p-4 sm:p-6">
        <PageHeader
          title="Time logs"
          description={<>Each guard&apos;s day: when they clocked in and out, the hours worked and anything the checks flagged.</>}
          actions={
            <>
              {can(me, P.timeLogsExport) ? (
                <div className="flex flex-wrap gap-2">
                  <Button icon={<DownloadOutlined />} href={headcountExportUrl}>
                    Export headcount
                  </Button>
                  <Button icon={<DownloadOutlined />} loading={exporting} onClick={exportCsv} title="Exports cover periods your agency has verified, or that you have signed off.">
                    Export CSV
                  </Button>
                </div>
              ) : null}
            </>
          }
        />

        <div className="mb-4 flex flex-col gap-3 rounded-lg border border-gray-100 bg-canvas p-3">
          <div className="overflow-x-auto">
            <Segmented
              value={preset ?? ""}
              options={PRESETS}
              onChange={(value) => {
                setRange(presetRange(value as Preset));
                setPage(1);
              }}
            />
          </div>
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-[auto_minmax(10rem,1fr)_minmax(10rem,1fr)_minmax(8rem,12rem)_auto]">
            <MobileRangePicker
              value={range}
              allowClear={false}
              onChange={(value) => {
                if (value?.[0] && value[1]) {
                  setRange([value[0], value[1]]);
                  setPage(1);
                }
              }}
            />
            <Select
              allowClear
              placeholder="All properties"
              value={siteId}
              options={(sites.data ?? []).map((s) => ({ value: s.id, label: s.name }))}
              onChange={(value) => {
                setSiteId(value);
                setPage(1);
              }}
            />
            <Input
              allowClear
              prefix={<SearchOutlined className="text-gray-400" />}
              placeholder="Search guard name"
              value={guardText}
              onChange={(e) => {
                setGuardText(e.target.value);
                setPage(1);
              }}
            />
            <Input
              allowClear
              prefix={<SearchOutlined className="text-gray-400" />}
              placeholder="Shift, e.g. DS"
              value={shiftText}
              onChange={(e) => {
                setShiftText(e.target.value);
                setPage(1);
              }}
            />
            <Button icon={<ClearOutlined />} disabled={!filtered} onClick={clearFilters}>
              Clear filters
            </Button>
          </div>
          <div className="flex flex-wrap items-center gap-3">
            <Select<DtrStatus>
              allowClear
              className="min-w-44"
              placeholder="Any status"
              value={status}
              options={(Object.keys(STATUS_LABEL) as DtrStatus[]).map((s) => ({ value: s, label: STATUS_LABEL[s] }))}
              onChange={(value) => {
                setStatus(value);
                setPage(1);
              }}
            />
            <Checkbox
              checked={anomalousOnly}
              onChange={(e) => {
                setAnomalousOnly(e.target.checked);
                setPage(1);
              }}
            >
              Flagged by checks only
            </Checkbox>
            <Checkbox
              checked={flaggedOnly}
              onChange={(e) => {
                setFlaggedOnly(e.target.checked);
                setPage(1);
              }}
            >
              With open comments only
            </Checkbox>
          </div>
        </div>

        <div className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-5">
          <Stat label="Regular hrs" value={logs.data?.totals.regular} />
          <Stat label="Overtime hrs" value={logs.data?.totals.overtime} />
          <Stat label="Night diff hrs" value={logs.data?.totals.nightDiff} />
          <Stat label="Holiday hrs" value={logs.data?.totals.holiday} />
          <Stat label="Flagged by checks" value={logs.data?.totals.anomalies} warn={(logs.data?.totals.anomalies ?? 0) > 0} />
        </div>
        {(logs.data?.totals.nonFinalRecords ?? 0) > 0 ? (
          <div className="-mt-2 mb-4 text-xs text-gray-500">
            Totals count posted days only. {logs.data?.totals.nonFinalRecords} day{logs.data?.totals.nonFinalRecords === 1 ? " below is" : "s below are"} not
            final yet, are not in these totals and may still change.
          </div>
        ) : null}

        <div className="mb-2 flex flex-wrap items-center gap-3">
          <Segmented
            value={view}
            onChange={(value) => setView(value === "grid" ? "grid" : "list")}
            options={[
              { value: "list", label: "List" },
              { value: "grid", label: "Grid" },
            ]}
          />
          <span className="text-sm text-gray-500">
            {view === "grid"
              ? `Hours per guard and day · ${rangeText}`
              : `${logs.data ? `${logs.data.total} time log${logs.data.total === 1 ? "" : "s"}` : "Loading…"} · ${rangeText}`}
          </span>
        </div>

        {view === "grid" ? <TimeLogsGrid from={from} to={to} siteId={siteId} guard={guard || undefined} /> : null}

        <Table<DtrRow>
          rowKey="id"
          size="middle"
          sticky
          loading={logs.isLoading || logs.isFetching}
          dataSource={logs.data?.rows ?? []}
          scroll={{ x: "max-content" }}
          className={`${view === "grid" ? "hidden " : ""}[&_.row-bad>td]:bg-red-500/10! [&_.row-warn>td]:bg-amber-500/10! [&_.row-draft>td]:text-gray-500!`}
          rowClassName={(r) =>
            !r.isFinal ? "row-draft" : r.absent || r.anomalies.some((a) => a.blocking) ? "row-bad" : r.anomalies.length > 0 ? "row-warn" : ""
          }
          pagination={{ current: page, pageSize: PAGE_SIZE, total: logs.data?.total ?? 0, showSizeChanger: false, hideOnSinglePage: true, onChange: setPage }}
          locale={{
            emptyText: (
              <Empty
                description={filtered ? "No time logs match these filters." : "No time logs for these dates yet. They appear once the agency processes the guards' punches."}
              >
                {filtered ? <Button onClick={clearFilters}>Clear filters</Button> : <Button onClick={() => setRange(presetRange("lastMonth"))}>Show last month</Button>}
              </Empty>
            ),
          }}
          columns={[
            {
              title: "Date",
              render: (_, r) => (
                <div className="whitespace-nowrap">
                  <div className="font-medium">{dayjs(r.workDate).format("MMM D")}</div>
                  <div className="text-xs text-gray-500">{dayjs(r.workDate).format("dddd")}</div>
                </div>
              ),
            },
            {
              title: "Guard",
              render: (_, r) => (
                <div>
                  <Link className="font-medium" href={guardLink(r.guardId, { from, to, siteId })}>
                    {r.guardName}
                  </Link>
                  <div className="text-xs text-gray-500">
                    {r.siteName} · {r.postName}
                  </div>
                </div>
              ),
            },
            {
              title: "Shift",
              render: (_, r) => (
                <div className="flex flex-wrap items-center gap-1">
                  <span>{r.shiftName}</span>
                  {dayTags(r).map((t) => (
                    <Tag key={t.label} color={t.color} title={t.title} className="m-0">
                      {t.label}
                    </Tag>
                  ))}
                </div>
              ),
            },
            {
              title: "Time in – out",
              render: (_, r) =>
                r.absent && !r.timeIn ? (
                  <span className="text-gray-400">No punch</span>
                ) : (
                  <div className="whitespace-nowrap">
                    <span className="font-mono">
                      {time(r.timeIn)} – {time(r.timeOut)}
                    </span>
                    {r.lateMinutes ? (
                      <Tag color="orange" className="ml-2">
                        {r.lateMinutes}m late
                      </Tag>
                    ) : null}
                  </div>
                ),
            },
            {
              title: "Hours",
              children: [
                { title: "Reg", align: "right", render: (_, r) => hours(r.regularHours) },
                { title: "OT", align: "right", render: (_, r) => hours(r.overtimeHours) },
                { title: "ND", align: "right", render: (_, r) => hours(r.nightDiffHours) },
                { title: "Hol", align: "right", render: (_, r) => hours(r.holidayHours) },
              ],
            },
            {
              title: "Review",
              render: (_, r) => (
                <div className="flex flex-wrap items-center gap-1">
                  {r.isFinal ? (
                    <Tag color={STATUS_COLOR[r.status]} className="m-0">
                      {STATUS_LABEL[r.status]}
                    </Tag>
                  ) : (
                    <Tag color="gold" title="Your agency has not posted this day yet, so it may still change." className="m-0">
                      Not final
                    </Tag>
                  )}
                  {r.anomalies.map((a) => (
                    <Tag key={a.type} color={a.blocking ? "red" : "orange"} title={a.detail ?? undefined} className="m-0">
                      {ANOMALY_LABEL[a.type] ?? a.type}
                    </Tag>
                  ))}
                  {r.flags.length > 0 ? (
                    <Tag color="purple" title={r.flags.map((f) => `${f.userName}: ${f.comment}`).join("\n")} className="m-0">
                      {r.flags.length} comment{r.flags.length === 1 ? "" : "s"}
                    </Tag>
                  ) : null}
                </div>
              ),
            },
            {
              title: "Actions",
              align: "right",
              fixed: "right",
              render: (_, r) =>
                canReview && r.isFinal && r.status !== "SignedOff" ? (
                  <RowAction title="Comment" icon={<FlagOutlined />} onClick={() => setFlagging(r)} />
                ) : null,
            },
          ]}
        />
      </div>

      {(periods.data?.length ?? 0) > 0 ? (
        <div className="cp-card p-4 sm:p-6">
          <h2 className="m-0 mb-1 text-base font-semibold">Verified periods</h2>
          <p className="mt-0 mb-3 text-sm text-gray-500">Each period&apos;s days and hours per guard. You can print or save it once it is signed off, or verified where your sign-off is optional.</p>
          <Table<DtrPeriod>
            rowKey="id"
            size="small"
            dataSource={periods.data ?? []}
            pagination={{ pageSize: 10, hideOnSinglePage: true }}
            scroll={{ x: "max-content" }}
            columns={[
              { title: "Period", render: (_, p) => `${dayjs(p.from).format("MMM D")} – ${dayjs(p.to).format("MMM D, YYYY")}` },
              {
                title: "Status",
                render: (_, p) =>
                  p.status === "SignedOff" ? (
                    <Tag color="green">Signed off by {p.signedOffBy}</Tag>
                  ) : p.signOffRequired ? (
                    <Tag color="blue">Waiting for sign-off</Tag>
                  ) : (
                    <Tag color="blue">Verified · your sign-off is optional</Tag>
                  ),
              },
              { title: "Verified by", render: (_, p) => `${p.verifiedBy} · ${dayjs(p.verifiedAt).format("MMM D, YYYY")}` },
              {
                title: "Actions",
                align: "right",
                fixed: "right",
                render: (_, p) => (
                  <div className="flex justify-end gap-2">
                    <RowAction title="View summary" icon={<EyeOutlined />} onClick={() => setViewingId(p.id)} />
                    {p.released ? (
                      <RowAction title="Print / PDF" icon={<FilePdfOutlined />} href={periodSummaryPdfUrl(p)} target="_blank" rel="noopener noreferrer" />
                    ) : null}
                  </div>
                ),
              },
            ]}
          />
        </div>
      ) : null}

      <PeriodSummaryModal period={viewing} onClose={() => setViewingId(null)} />

      <Modal
        title={flagging ? `Comment on ${flagging.guardName} — ${flagging.workDate}` : ""}
        open={!!flagging}
        okText="Send to agency"
        okButtonProps={{ disabled: !comment.trim() }}
        confirmLoading={addFlag.isPending}
        onOk={submitFlag}
        onCancel={() => setFlagging(null)}
        destroyOnHidden
      >
        <Input.TextArea rows={4} maxLength={1000} showCount value={comment} onChange={(e) => setComment(e.target.value)} placeholder="What looks wrong with this line?" />
      </Modal>
    </div>
  );
}

/** The range a link asked for, if it is a valid one; otherwise the last 7 days. */
function linkedRange(from: string | null, to: string | null): [Dayjs, Dayjs] {
  const iso = /^\d{4}-\d{2}-\d{2}$/;
  const start = from && iso.test(from) ? dayjs(from) : null;
  const end = to && iso.test(to) ? dayjs(to) : null;
  return start?.isValid() && end?.isValid() && !end.isBefore(start) ? [start, end] : [dayjs().subtract(6, "day"), dayjs()];
}

function Stat({ label, value, warn }: { label: string; value?: number; warn?: boolean }) {
  const muted = value === undefined || value === 0;
  return (
    <div className="rounded-lg border border-gray-100 bg-canvas px-3 py-2">
      <div className="text-xs text-gray-500">{label}</div>
      <div className={`text-lg font-semibold ${warn ? "text-orange-600" : muted ? "text-gray-400" : ""}`}>
        {value === undefined ? "—" : Number.isInteger(value) ? value : value.toFixed(2)}
      </div>
    </div>
  );
}
