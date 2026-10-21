"use client";

import { CheckCircleOutlined, DownloadOutlined, FlagOutlined, WarningOutlined } from "@ant-design/icons";
import { Alert, App, Button, Input, Modal, Select, Table, Tag } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import { useMemo, useState } from "react";
import { P, can } from "@/lib/permissions";
import { useAddFlag, useDtr, useHeadcount, usePeriods, useSignOff, useSites } from "@/lib/queries";
import type { DtrPeriod, DtrRow, SessionUser } from "@/lib/types";
import { MobileRangePicker } from "@/components/mobile-range-picker";

const DATE = "YYYY-MM-DD";
const PAGE_SIZE = 50;

const ANOMALY_LABEL: Record<string, string> = {
  MissingTimeOut: "Missing time-out",
  MissingTimeIn: "Missing time-in",
  DuplicatePunch: "Duplicate punch",
  UnapprovedOvertime: "Unapproved OT",
  Tardiness: "Late",
  Undertime: "Undertime",
};

const STATUS_COLOR = { Pending: "default", Verified: "blue", SignedOff: "green" } as const;
const STATUS_LABEL = { Pending: "Not yet verified", Verified: "Verified", SignedOff: "Signed off" } as const;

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
  const [range, setRange] = useState<[Dayjs, Dayjs]>([dayjs().subtract(6, "day"), dayjs()]);
  const [siteId, setSiteId] = useState<string | undefined>();
  const [guard, setGuard] = useState("");
  const [shift, setShift] = useState("");
  const [page, setPage] = useState(1);
  const [flagging, setFlagging] = useState<DtrRow | null>(null);
  const [comment, setComment] = useState("");

  const from = range[0].format(DATE);
  const to = range[1].format(DATE);
  const sites = useSites();
  const logs = useDtr({ from, to, siteId, guard: guard || undefined, shift: shift || undefined, page, pageSize: PAGE_SIZE });
  const headcount = useHeadcount({ from, to, siteId });
  const periods = usePeriods();
  const signOff = useSignOff();
  const addFlag = useAddFlag();

  const short = useMemo(() => (headcount.data ?? []).filter((h) => h.status === "Short"), [headcount.data]);
  const awaiting = useMemo(() => (periods.data ?? []).filter((p) => p.status === "Verified"), [periods.data]);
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

  const exportUrl = `/api/export/time-logs?${new URLSearchParams({ from, to, ...(siteId ? { siteId } : {}), ...(guard ? { guard } : {}), ...(shift ? { shift } : {}) })}`;

  return (
    <div className="flex flex-col gap-4">
      {awaiting.map((p) => (
        <Alert
          key={p.id}
          type="info"
          showIcon
          title={`Time logs from ${p.from} to ${p.to} were verified by ${p.verifiedBy} and are waiting for your sign-off.`}
          action={
            canSignOff ? (
              <Button size="small" type="primary" icon={<CheckCircleOutlined />} onClick={() => confirmSignOff(p)}>
                Review &amp; sign off
              </Button>
            ) : undefined
          }
        />
      ))}

      {short.length > 0 ? (
        <Alert
          type="warning"
          showIcon
          icon={<WarningOutlined />}
          title={`${short.length} short-staffed post${short.length === 1 ? "" : "s"} in this range`}
          description={short.slice(0, 5).map((h) => `${h.workDate} · ${h.postName} (${h.shiftName}): ${h.actual} of ${h.required}`).join("  |  ") + (short.length > 5 ? "  …" : "")}
        />
      ) : null}

      <div className="rounded-xl bg-white p-4 sm:p-6">
        <div className="mb-4 flex flex-wrap items-end gap-3">
          <h1 className="m-0 mr-auto text-xl font-semibold">Time logs</h1>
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
            placeholder="All sites"
            className="w-full sm:w-auto sm:min-w-40"
            value={siteId}
            options={(sites.data ?? []).map((s) => ({ value: s.id, label: s.name }))}
            onChange={(value) => {
              setSiteId(value);
              setPage(1);
            }}
          />
          <Input.Search
            allowClear
            placeholder="Guard name"
            className="w-full sm:w-44"
            onSearch={(value) => {
              setGuard(value);
              setPage(1);
            }}
          />
          <Input.Search
            allowClear
            placeholder="Shift"
            className="w-full sm:w-32"
            onSearch={(value) => {
              setShift(value);
              setPage(1);
            }}
          />
          {can(me, P.timeLogsExport) ? (
            <Button icon={<DownloadOutlined />} href={exportUrl}>
              Export CSV
            </Button>
          ) : null}
        </div>

        {logs.data ? (
          <div className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-5">
            <Stat label="Regular hrs" value={logs.data.totals.regular} />
            <Stat label="Overtime hrs" value={logs.data.totals.overtime} />
            <Stat label="Night diff hrs" value={logs.data.totals.nightDiff} />
            <Stat label="Holiday hrs" value={logs.data.totals.holiday} />
            <Stat label="Flagged by checks" value={logs.data.totals.anomalies} warn={logs.data.totals.anomalies > 0} />
          </div>
        ) : null}

        <Table<DtrRow>
          rowKey="id"
          size="small"
          loading={logs.isLoading || logs.isFetching}
          dataSource={logs.data?.rows ?? []}
          scroll={{ x: "max-content" }}
          pagination={{ current: page, pageSize: PAGE_SIZE, total: logs.data?.total ?? 0, showSizeChanger: false, onChange: setPage }}
          columns={[
            { title: "Date", dataIndex: "workDate" },
            { title: "Site / post", render: (_, r) => <div><div>{r.siteName}</div><div className="text-xs text-gray-500">{r.postName}</div></div> },
            { title: "Guard", dataIndex: "guardName" },
            {
              title: "Shift",
              render: (_, r) => (
                <div className="flex flex-wrap items-center gap-1">
                  <span>{r.shiftName}</span>
                  {dayTags(r).map((t) => (
                    <Tag key={t.label} color={t.color} title={t.title}>
                      {t.label}
                    </Tag>
                  ))}
                </div>
              ),
            },
            { title: "In", render: (_, r) => time(r.timeIn) },
            { title: "Out", render: (_, r) => time(r.timeOut) },
            { title: "Late", render: (_, r) => (r.lateMinutes ? `${r.lateMinutes}m` : "—") },
            { title: "Reg", align: "right", render: (_, r) => hours(r.regularHours) },
            { title: "OT", align: "right", render: (_, r) => hours(r.overtimeHours) },
            { title: "ND", align: "right", render: (_, r) => hours(r.nightDiffHours) },
            { title: "Hol", align: "right", render: (_, r) => hours(r.holidayHours) },
            {
              title: "Checks",
              render: (_, r) => (
                <div className="flex flex-wrap gap-1">
                  {r.anomalies.map((a) => (
                    <Tag key={a.type} color={a.blocking ? "red" : "orange"} title={a.detail ?? undefined}>
                      {ANOMALY_LABEL[a.type] ?? a.type}
                    </Tag>
                  ))}
                  {r.flags.length > 0 ? <Tag color="purple" title={r.flags.map((f) => `${f.userName}: ${f.comment}`).join("\n")}>{r.flags.length} comment{r.flags.length === 1 ? "" : "s"}</Tag> : null}
                </div>
              ),
            },
            { title: "Status", render: (_, r) => <Tag color={STATUS_COLOR[r.status]}>{STATUS_LABEL[r.status]}</Tag> },
            {
              title: "",
              render: (_, r) =>
                canReview && r.status !== "SignedOff" ? (
                  <Button size="small" icon={<FlagOutlined />} onClick={() => setFlagging(r)}>
                    Comment
                  </Button>
                ) : null,
            },
          ]}
        />
      </div>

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

function Stat({ label, value, warn }: { label: string; value: number; warn?: boolean }) {
  return (
    <div className="rounded-lg border border-gray-100 bg-canvas px-3 py-2">
      <div className="text-xs text-gray-500">{label}</div>
      <div className={`text-lg font-semibold ${warn ? "text-orange-600" : ""}`}>{Number.isInteger(value) ? value : value.toFixed(2)}</div>
    </div>
  );
}
