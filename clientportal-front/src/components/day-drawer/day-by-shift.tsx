"use client";

import { RightOutlined, SearchOutlined } from "@ant-design/icons";
import { Input, Tag } from "antd";
import dayjs from "dayjs";
import { useMemo, useState } from "react";
import { concernTag, dayTags } from "@/app/(portal)/time-logs/dtr-columns";
import type { DtrRow } from "@/lib/types";

const clock = (value: string | null) => (value ? dayjs(value).format("h:mm A") : "—");
/** The same hours the grid's cells add up: regular, holiday and overtime. */
const worked = (r: DtrRow) => r.regularHours + r.holidayHours + r.overtimeHours;
const hours = (n: number) => String(Number(n.toFixed(2)));

function Figure({ label, value, warn }: { label: string; value: string | number; warn?: boolean }) {
  return (
    <div className="rounded-lg border border-gray-100 px-3 py-2">
      <div className="text-xs text-gray-500">{label}</div>
      <div className={`text-lg font-semibold tabular-nums ${warn ? "text-red-600" : ""}`}>{value}</div>
    </div>
  );
}

/** Everyone's time logs on one day, under the shift each worked. Selecting a guard opens that guard's day. */
export function DayByShift({ rows, total, onPick }: { rows: DtrRow[]; total: number; onPick: (guardId: string) => void }) {
  const [search, setSearch] = useState("");
  const present = rows.filter((r) => r.timeIn).length;
  const absent = rows.filter((r) => r.absent && !r.timeIn).length;

  const shifts = useMemo(() => {
    const term = search.trim().toLowerCase();
    const groups = new Map<string, DtrRow[]>();
    for (const r of rows) {
      if (term && !r.guardName.toLowerCase().includes(term)) continue;
      const name = r.shiftName || "No shift";
      groups.set(name, [...(groups.get(name) ?? []), r]);
    }
    return [...groups].sort(([a], [b]) => a.localeCompare(b)).map(([name, list]) => ({ name, list: list.sort((a, b) => a.guardName.localeCompare(b.guardName)) }));
  }, [rows, search]);

  return (
    <div className="flex flex-col gap-4">
      <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
        <Figure label="Guards due" value={present + absent} />
        <Figure label="Present" value={present} />
        <Figure label="Absent" value={absent} warn={absent > 0} />
        <Figure label="Total hrs" value={hours(rows.reduce((sum, r) => sum + worked(r), 0))} />
      </div>
      <Input allowClear prefix={<SearchOutlined className="text-gray-400" />} placeholder="Search guard name" value={search} onChange={(e) => setSearch(e.target.value)} />
      {total > rows.length ? <p className="m-0 text-xs text-gray-500">Showing the first {rows.length} of {total} time logs. The figures above count only these.</p> : null}
      {shifts.length === 0 ? <p className="m-0 text-sm text-gray-500">No guard matches your search.</p> : null}
      {shifts.map(({ name, list }) => (
        <section key={name} aria-label={name}>
          <div className="mb-1 flex items-baseline justify-between gap-2 text-sm">
            <h3 className="m-0 text-sm font-semibold">{name}</h3>
            <span className="text-xs text-gray-500">
              {list.filter((r) => r.timeIn).length} present · {hours(list.reduce((sum, r) => sum + worked(r), 0))} hrs
            </span>
          </div>
          <div className="overflow-hidden rounded-xl border border-gray-200">
            {list.map((r) => (
              <button
                key={r.id}
                type="button"
                className="flex w-full cursor-pointer items-center gap-3 border-0 border-b border-gray-100 bg-transparent px-3 py-2 text-left font-[inherit] text-[inherit] last:border-b-0 hover:bg-gray-50"
                onClick={() => onPick(r.guardId)}
              >
                <span className="min-w-0 flex-1">
                  <span className="block truncate text-sm font-medium">{r.guardName}</span>
                  <span className="block text-xs text-gray-500 tabular-nums">
                    {r.timeIn || r.timeOut ? `${clock(r.timeIn)} – ${clock(r.timeOut)}` : "No punch"}
                    {r.lateMinutes ? ` · ${r.lateMinutes} min late` : ""}
                  </span>
                </span>
                <span className="flex flex-wrap justify-end gap-1">
                  {[...dayTags(r), ...concernTag(r)].map((t) => (
                    <Tag key={t.label} color={t.color} title={t.title} className="m-0">
                      {t.label}
                    </Tag>
                  ))}
                </span>
                <span className="w-10 text-right text-sm font-semibold tabular-nums">{worked(r) > 0 ? hours(worked(r)) : ""}</span>
                <RightOutlined className="text-xs text-gray-400" />
              </button>
            ))}
          </div>
        </section>
      ))}
    </div>
  );
}
