"use client";

import { ClearOutlined, DownloadOutlined, SearchOutlined } from "@ant-design/icons";
import { Alert, App, Button, Checkbox, Empty, Input, Segmented, Select } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { guardLink } from "../analytics/analytics-shared";
import { useEffect, useMemo, useState } from "react";
import { PageHeader } from "@/components/page-header";
import { P, can } from "@/lib/permissions";
import { useDtr, usePeriods, useSites } from "@/lib/queries";
import type { DayTarget, DtrRow, DtrStatus, SessionUser } from "@/lib/types";
import { MobileRangePicker } from "@/components/mobile-range-picker";
import { PostingNotice } from "@/components/posting-notice";
import { ShortStaffedNotice } from "@/components/short-staffed-notice";
import { DayDrawer } from "@/components/day-drawer/day-drawer";
import { useUrlFilters } from "@/lib/use-url-filters";
import { DTR_ROW_COLORS, STATUS_LABEL, dtrColumns, dtrRowClass } from "./dtr-columns";
import { TimeLogsGrid } from "./time-logs-grid";
import { FitTable } from "@/components/fit-table";

const DATE = "YYYY-MM-DD";
const PAGE_SIZE = 50;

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

export function TimeLogsView({ me }: { me: SessionUser }) {
  const { message } = App.useApp();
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
  // The day opened from the grid or the list, kept in the address so a notification leads straight to it.
  const { values: opened, set: setOpened } = useUrlFilters({ day: "", person: "" });
  const openDay = (target: DayTarget) => setOpened({ day: target.day, person: target.person ?? "" });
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
  const periods = usePeriods();

  const awaiting = useMemo(() => (periods.data ?? []).filter((p) => p.status === "Verified"), [periods.data]);
  const canReview = can(me, P.timeLogsReview);

  const fail = (e: unknown) => message.error(e instanceof Error ? e.message : "The request failed.");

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
      {awaiting.length > 0 ? (
        <Alert
          type="info"
          showIcon
          title={
            awaiting.length === 1
              ? `Time logs from ${awaiting[0].from} to ${awaiting[0].to} are ready for you to verify.`
              : `${awaiting.length} time-log periods are ready for you to verify.`
          }
          action={
            <Link href={awaiting.length === 1 ? `/dtr-verification?period=${awaiting[0].id}` : "/dtr-verification"}>
              <Button size="small" type="primary">
                Open DTR verification
              </Button>
            </Link>
          }
        />
      ) : null}

      <ShortStaffedNotice from={from} to={to} siteId={siteId} />

      <PostingNotice
        from={from}
        to={to}
        onShowPosted={(through) => {
          setRange([dayjs(through).subtract(6, "day"), dayjs(through)]);
          setPage(1);
        }}
      />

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
              With open concerns only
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

        {view === "grid" ? <TimeLogsGrid from={from} to={to} siteId={siteId} guard={guard || undefined} onOpen={openDay} /> : null}

        <FitTable<DtrRow>
          rowKey="id"
          size="middle"
          loading={logs.isLoading || logs.isFetching}
          dataSource={logs.data?.rows ?? []}
          className={`${view === "grid" ? "hidden " : ""}${DTR_ROW_COLORS}`}
          rowClassName={dtrRowClass}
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
          columns={dtrColumns({ guardHref: (r) => guardLink(r.guardId, { from, to, siteId }), onOpen: (r) => openDay({ day: r.workDate, person: r.guardId }) })}
        />
      </div>

      <DayDrawer
        target={opened.day ? { day: opened.day, person: opened.person || undefined } : null}
        from={from}
        to={to}
        siteId={siteId}
        canReview={canReview}
        onOpen={openDay}
        onClose={() => setOpened({ day: "", person: "" })}
      />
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
