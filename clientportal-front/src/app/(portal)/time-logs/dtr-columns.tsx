import { EyeOutlined } from "@ant-design/icons";
import { Tag, type TableProps } from "antd";
import dayjs from "dayjs";
import Link from "next/link";
import { RowAction } from "@/components/row-action";
import type { DtrRow } from "@/lib/types";

const ANOMALY_LABEL: Record<string, string> = {
  MissingTimeOut: "Missing time-out",
  MissingTimeIn: "Missing time-in",
  UnapprovedOvertime: "Unapproved OT",
  Tardiness: "Late",
  Undertime: "Undertime",
};

const STATUS_COLOR = { Pending: "default", Verified: "blue", SignedOff: "green" } as const;
export const STATUS_LABEL = { Pending: "Not yet verified", Verified: "Verified", SignedOff: "Signed off" } as const;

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

export type DayTag = { label: string; color: string; title?: string };

/** Why a day is special: its day type, an absence or leave, and a reliever or augmentation deployment. Ordinary days have none. */
export function dayTags(r: DtrRow): DayTag[] {
  const tags: DayTag[] = [];
  if (r.absent) tags.push({ label: "Absent", color: "red" });
  if (r.leaveHours > 0) tags.push({ label: r.leaveType ?? "Leave", color: "gold", title: `${r.leaveHours.toFixed(2)} hrs` });
  const dayType = DAY_TYPE_LABEL[r.dayType];
  if (dayType) tags.push({ label: dayType, color: r.dayType === "RestDay" ? "default" : "magenta" });
  if (r.deploymentRole && r.deploymentRole !== "Regular") tags.push({ label: r.deploymentRole, color: "cyan", title: r.eventTag ?? undefined });
  return tags;
}

/** The open concerns on a row, named by the weightier kind. */
export function concernTag(r: DtrRow): DayTag[] {
  const open = r.flags.filter((f) => !f.resolved);
  if (open.length === 0) return [];
  const disputed = open.some((f) => f.kind === "Dispute");
  return [{ label: disputed ? "Disputed" : "Comment", color: disputed ? "red" : "gold", title: open.map((f) => `${f.userName}: ${f.comment}`).join("\n") }];
}

/** Where a row stands and what the checks and the client raised on it. */
export function reviewTags(r: DtrRow): DayTag[] {
  return [
    r.isFinal
      ? { label: STATUS_LABEL[r.status], color: STATUS_COLOR[r.status] }
      : { label: "Not final", color: "gold", title: "Your agency has not posted this day yet, so it may still change." },
    ...r.anomalies.map((a) => ({ label: ANOMALY_LABEL[a.type] ?? a.type, color: a.blocking ? "red" : "orange", title: a.detail ?? undefined })),
    ...concernTag(r),
  ];
}

/** The row colours `dtrRowClass` names; put on the table. */
export const DTR_ROW_COLORS = "[&_.row-bad>td]:bg-red-500/10! [&_.row-warn>td]:bg-amber-500/10! [&_.row-draft>td]:text-gray-500!";

export const dtrRowClass = (r: DtrRow) =>
  !r.isFinal ? "row-draft" : r.absent || r.anomalies.some((a) => a.blocking) ? "row-bad" : r.anomalies.length > 0 ? "row-warn" : "";

/** The columns of a list of time logs, a row per guard and day. `onOpen` opens the row's day, where concerns are raised. */
export function dtrColumns({ guardHref, onOpen }: { guardHref: (row: DtrRow) => string; onOpen: (row: DtrRow) => void }): NonNullable<TableProps<DtrRow>["columns"]> {
  return [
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
          <Link className="font-medium" href={guardHref(r)}>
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
          {reviewTags(r).map((t) => (
            <Tag key={t.label} color={t.color} title={t.title} className="m-0">
              {t.label}
            </Tag>
          ))}
        </div>
      ),
    },
    {
      title: "Actions",
      align: "right",
      fixed: "right",
      render: (_, r) => <RowAction title="Open day" icon={<EyeOutlined />} onClick={() => onOpen(r)} />,
    },
  ];
}
