"use client";

import { Alert, Empty, Table, Tag } from "antd";
import dayjs from "dayjs";
import Link from "next/link";
import { useDtrGrid } from "@/lib/queries";
import type { DtrGridCell, DtrGridRow } from "@/lib/types";
import { FitTable } from "@/components/fit-table";

const HOLIDAYS = new Set(["Legal", "Special", "DoubleLegal", "RestLegal", "RestSpecial", "RestDoubleLegal"]);

const hours = (n: number) => (n % 1 === 0 ? n.toFixed(0) : n.toFixed(2).replace(/0$/, ""));

function cellText(cell: DtrGridCell | null): string {
  if (!cell) return "";
  return cell.hours > 0 ? hours(cell.hours) : (cell.code ?? "");
}

/**
 * The range as a grid, like the agency's DTR grid: a row per guard and shift (day or night), a column per day with the hours worked, AB for an
 * absence and LV for leave. Holidays are shaded. Posted days only, like the list's totals.
 */
export function TimeLogsGrid({ from, to, siteId, guard }: { from: string; to: string; siteId?: string; guard?: string }) {
  const grid = useDtrGrid({ from, to, siteId, guard }, true);
  const dates = grid.data?.dates ?? [];

  if (grid.isError) return <Alert type="error" showIcon title={grid.error instanceof Error ? grid.error.message : "The grid could not be loaded."} />;

  return (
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
            <div className="text-center leading-tight">
              <div>{dayjs(d).date()}</div>
              <div className="text-[10px] font-normal text-gray-500">{dayjs(d).format("dd")}</div>
            </div>
          ),
          align: "center" as const,
          onCell: (r: DtrGridRow) => {
            const cell = r.days[i];
            return { className: cell && HOLIDAYS.has(cell.dayType) ? "bg-pink-50" : cell?.code === "AB" ? "bg-red-50" : "" };
          },
          render: (_: unknown, r: DtrGridRow) => <span className={r.days[i]?.code === "AB" ? "text-red-600" : ""}>{cellText(r.days[i])}</span>,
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
                {total > 0 ? hours(total) : ""}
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
  );
}
