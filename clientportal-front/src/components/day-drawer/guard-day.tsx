"use client";

import { Skeleton, Tag, Timeline } from "antd";
import dayjs from "dayjs";
import { dayTags, reviewTags } from "@/app/(portal)/time-logs/dtr-columns";
import { usePunches } from "@/lib/queries";
import type { DtrRow } from "@/lib/types";

const clock = (value: string | null) => (value ? dayjs(value).format("h:mm A") : "—");
/** How the device recorded a punch; a plain "punch" says nothing more. */
const PUNCH_LABEL: Record<string, string> = { in: "In", out: "Out" };
const hours = (n: number) => (n ? String(Number(n.toFixed(2))) : "0");

function Figure({ label, value, warn }: { label: string; value: string; warn?: boolean }) {
  return (
    <div className="rounded-lg border border-gray-100 px-3 py-2">
      <div className="text-xs text-gray-500">{label}</div>
      <div className={`text-base font-semibold tabular-nums ${warn ? "text-orange-600" : ""}`}>{value}</div>
    </div>
  );
}

/** Every punch the day was worked out from. Days not posted yet have none to show. */
function Punches({ row }: { row: DtrRow }) {
  const punches = usePunches(row.isFinal ? row.id : undefined);
  if (!row.isFinal) return null;
  if (punches.isLoading) return <Skeleton active title={false} paragraph={{ rows: 2 }} />;
  const items = punches.data ?? [];
  return (
    <div>
      <div className="mb-3 text-xs font-semibold text-gray-500">Punches</div>
      {items.length === 0 ? (
        <p className="m-0 text-sm text-gray-500">{punches.isError ? "The punches could not be loaded." : "No punches recorded."}</p>
      ) : (
        <Timeline
          className="mb-0!"
          items={items.map((p) => ({
            content: (
              <span className="text-sm">
                <span className="font-medium tabular-nums">{dayjs(p.at).format("MMM D, h:mm A")}</span> <span className="text-gray-500">{PUNCH_LABEL[p.kind]}</span>
              </span>
            ),
          }))}
        />
      )}
    </div>
  );
}

/** One guard's day: the shift, in and out, the hours and what they were worked out from. */
export function GuardDay({ rows }: { rows: DtrRow[] }) {
  return (
    <div className="flex flex-col gap-4">
      <div>
        <h2 className="m-0 text-lg font-semibold">{rows[0].guardName}</h2>
        <div className="text-sm text-gray-500">
          {rows[0].siteName}
          {rows[0].postName !== rows[0].siteName ? ` · ${rows[0].postName}` : ""}
        </div>
      </div>
      {rows.map((r) => (
        <div key={r.id} className="flex flex-col gap-3 rounded-xl border border-gray-200 p-3">
          <div className="flex flex-wrap items-center gap-2">
            <span className="font-medium">{r.shiftName || "No shift"}</span>
            {[...dayTags(r), ...reviewTags(r)].map((t) => (
              <Tag key={t.label} color={t.color} title={t.title} className="m-0">
                {t.label}
              </Tag>
            ))}
          </div>
          <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
            <Figure label="Time in" value={clock(r.timeIn)} />
            <Figure label="Time out" value={clock(r.timeOut)} />
            <Figure label="Late" value={`${r.lateMinutes} min`} warn={r.lateMinutes > 0} />
            <Figure label="Undertime" value={`${r.undertimeMinutes} min`} warn={r.undertimeMinutes > 0} />
            <Figure label="Regular hrs" value={hours(r.regularHours)} />
            <Figure label="Overtime hrs" value={hours(r.overtimeHours)} />
            <Figure label="Night diff hrs" value={hours(r.nightDiffHours)} />
            <Figure label="Holiday hrs" value={hours(r.holidayHours)} />
          </div>
          <Punches row={r} />
        </div>
      ))}
    </div>
  );
}
