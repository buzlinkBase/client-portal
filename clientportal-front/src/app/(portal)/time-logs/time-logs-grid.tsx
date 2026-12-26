"use client";

import { Alert, Empty, Table, Tag } from "antd";
import type { ReactNode } from "react";
import dayjs from "dayjs";
import Link from "next/link";
import { useDtrGrid } from "@/lib/queries";
import type { DayTarget, DtrGridCell, DtrGridRow } from "@/lib/types";
import { FitTable } from "@/components/fit-table";

const HOLIDAYS = new Set(["Legal", "Special", "DoubleLegal", "RestLegal", "RestSpecial", "RestDoubleLegal"]);

const hours = (n: number) => (n % 1 === 0 ? n.toFixed(0) : n.toFixed(2).replace(/0$/, ""));

function cellText(cell: DtrGridCell | null): string {
  if (!cell) return "";
  return cell.hours > 0 ? hours(cell.hours) : (cell.code ?? "");
}

interface OpenConcerns {
  openDisputes: number;
  openComments: number;
}

const concernText = (c: OpenConcerns | undefined) =>
  c && c.openDisputes + c.openComments > 0
    ? [c.openDisputes > 0 ? `${c.openDisputes} open dispute${c.openDisputes === 1 ? "" : "s"}` : "", c.openComments > 0 ? `${c.openComments} open comment${c.openComments === 1 ? "" : "s"}` : ""]
        .filter(Boolean)
        .join(", ")
    : "";

/** A day of the grid as a button that opens it, with a dot in the corner while a concern on it is open. */
function DayButton({ label, concerns, onClick, className = "", children }: { label: string; concerns?: OpenConcerns; onClick: () => void; className?: string; children: ReactNode }) {
  const open = concernText(concerns);
  return (
    <button
      type="button"
      title={open ? `${open}. Select to see the time logs.` : "Select to see the time logs."}
      aria-label={`${label}${open ? `, ${open}` : ""}`}
      onClick={onClick}
      className={`relative min-h-7 w-full min-w-9 cursor-pointer rounded-md border-0 bg-transparent px-1 py-0.5 font-[inherit] text-[inherit] tabular-nums hover:bg-primary/15 focus-visible:outline-2 focus-visible:outline-primary ${className}`}
    >
      {children}
      {open ? <ConcernDot dispute={(concerns?.openDisputes ?? 0) > 0} className="absolute top-0 right-0" /> : null}
    </button>
  );
}

const ConcernDot = ({ dispute, className = "" }: { dispute: boolean; className?: string }) => (
  <span aria-hidden className={`inline-block size-2 rounded-full ${dispute ? "bg-red-500" : "bg-amber-500"} ${className}`} />
);

/**
 * The range as a grid, like the agency's DTR grid: a row per guard and shift (day or night), a column per day with the hours worked, AB for an
 * absence and LV for leave. Holidays are shaded. Posted days only, like the list's totals. With a period, only the rows that period holds.
 * Selecting a cell opens that guard's day; a date or its total opens everyone's.
 */
export function TimeLogsGrid({ from, to, siteId, guard, periodId, onOpen }: {
  from: string;
  to: string;
  siteId?: string;
  guard?: string;
  periodId?: string;
  onOpen: (target: DayTarget) => void;
}) {
  const grid = useDtrGrid({ from, to, siteId, guard, periodId }, true);
  const dates = grid.data?.dates ?? [];

  if (grid.isError) return <Alert type="error" showIcon title={grid.error instanceof Error ? grid.error.message : "The grid could not be loaded."} />;

  const dayLabel = (d: string) => dayjs(d).format("MMMM D");

  return (
    <>
    <div className="mb-2 flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-gray-500">
      <span>Select a day or a total to see its time logs or raise a concern.</span>
      <span className="flex items-center gap-1.5">
        <ConcernDot dispute /> Open dispute
      </span>
      <span className="flex items-center gap-1.5">
        <ConcernDot dispute={false} /> Open comment
      </span>
    </div>
    <FitTable<DtrGridRow>
      rowKey={(r) => `${r.guardId}-${r.shift}`}
      size="small"
      bordered
      loading={grid.isLoading || grid.isFetching}
      dataSource={grid.data?.rows ?? []}
      pagination={false}
      locale={{
        emptyText: (
          <Empty description="No posted time logs for these dates. Days show here once your agency posts them; live attendance is on the Overview.">
            <Link href="/">Open the Overview</Link>
          </Empty>
        ),
      }}
      columns={[
        {
          title: "Guard",
          fixed: "left",
          render: (_, r) => (
            <div className="whitespace-nowrap">
              <div>{r.guardName}</div>
              {r.guardCode ? <div className="text-xs text-gray-500">{r.guardCode}</div> : null}
            </div>
          ),
        },
        { title: "Shift", render: (_, r) => <Tag color={r.shift === "Night" ? "geekblue" : "gold"}>{r.shift === "Night" ? "NS" : "DS"}</Tag> },
        ...dates.map((d, i) => ({
          key: d,
          title: (
            <DayButton label={`${dayLabel(d)}, everyone`} concerns={grid.data?.dayConcerns[i]} onClick={() => onOpen({ day: d })} className="text-center leading-tight">
              <span className="block">{dayjs(d).date()}</span>
              <span className="block text-[10px] font-normal text-gray-500">{dayjs(d).format("dd")}</span>
            </DayButton>
          ),
          align: "center" as const,
          onCell: (r: DtrGridRow) => {
            const cell = r.days[i];
            return { className: cell && HOLIDAYS.has(cell.dayType) ? "bg-pink-50" : cell?.code === "AB" ? "bg-red-50" : "" };
          },
          render: (_: unknown, r: DtrGridRow) => {
            const cell = r.days[i];
            if (!cell) return null;
            return (
              <DayButton
                label={`${r.guardName}, ${dayLabel(d)}: ${cellText(cell) || "no hours"}`}
                concerns={cell}
                onClick={() => onOpen({ day: d, person: r.guardId })}
                className={cell.code === "AB" ? "text-red-600" : ""}
              >
                {cellText(cell)}
              </DayButton>
            );
          },
        })),
        { title: "Total hrs", align: "right", fixed: "right", render: (_, r) => <strong>{hours(r.totalHours)}</strong> },
        { title: "Days", align: "right", render: (_, r) => r.daysWorked },
      ]}
      summary={() =>
        grid.data && grid.data.rows.length > 0 ? (
          <Table.Summary.Row>
            <Table.Summary.Cell index={0} colSpan={2}>
              <strong>Hours per day</strong>
            </Table.Summary.Cell>
            {grid.data.dayTotals.map((total, i) => (
              <Table.Summary.Cell key={dates[i]} index={i + 2} align="center">
                {total > 0 ? (
                  <DayButton label={`${dayLabel(dates[i])}, ${hours(total)} hours in total`} onClick={() => onOpen({ day: dates[i] })} className="font-semibold">
                    {hours(total)}
                  </DayButton>
                ) : null}
              </Table.Summary.Cell>
            ))}
            <Table.Summary.Cell index={dates.length + 2} align="right">
              <strong>{hours(grid.data.rows.reduce((sum, r) => sum + r.totalHours, 0))}</strong>
            </Table.Summary.Cell>
            <Table.Summary.Cell index={dates.length + 3} />
          </Table.Summary.Row>
        ) : null
      }
    />
    </>
  );
}
