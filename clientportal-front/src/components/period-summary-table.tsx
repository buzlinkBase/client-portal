"use client";

import { Alert, Table } from "antd";
import { usePeriodSummary } from "@/lib/queries";
import type { DtrPeriod, PeriodGuardLine } from "@/lib/types";

const hours = (n: number) => (n ? n.toFixed(2) : "—");
const count = (n: number) => (n ? String(n) : "—");

/** A period's printable summary; it opens in a new tab like every other printout. */
export const periodSummaryPdfUrl = (p: DtrPeriod) => `/api/download/dtr-periods/${p.id}/summary.pdf`;

/** A verified period's days and hours per guard, so it can be checked before it is signed off or billed. */
export function PeriodSummaryTable({ periodId }: { periodId: string }) {
  const summary = usePeriodSummary(periodId);
  const data = summary.data;

  const daysWorked = data?.guards.reduce((sum, g) => sum + g.daysWorked, 0) ?? 0;
  const daysAbsent = data?.guards.reduce((sum, g) => sum + g.daysAbsent, 0) ?? 0;
  const late = data?.guards.reduce((sum, g) => sum + g.lateMinutes, 0) ?? 0;

  if (summary.isError) return <Alert type="error" showIcon title={summary.error instanceof Error ? summary.error.message : "The totals could not be loaded."} />;

  return (
    <Table<PeriodGuardLine>
      rowKey={(g) => `${g.guardCode}-${g.guardName}`}
      size="small"
      loading={summary.isLoading}
      dataSource={data?.guards ?? []}
      pagination={false}
      scroll={{ x: "max-content" }}
      summary={() =>
        data ? (
          <Table.Summary.Row className="font-semibold">
            <Table.Summary.Cell index={0}>Total</Table.Summary.Cell>
            <Table.Summary.Cell index={1} align="right">
              {daysWorked}
            </Table.Summary.Cell>
            <Table.Summary.Cell index={2} align="right">
              {count(daysAbsent)}
            </Table.Summary.Cell>
            <Table.Summary.Cell index={3} align="right">
              {hours(data.totals.regular)}
            </Table.Summary.Cell>
            <Table.Summary.Cell index={4} align="right">
              {hours(data.totals.overtime)}
            </Table.Summary.Cell>
            <Table.Summary.Cell index={5} align="right">
              {hours(data.totals.nightDiff)}
            </Table.Summary.Cell>
            <Table.Summary.Cell index={6} align="right">
              {hours(data.totals.holiday)}
            </Table.Summary.Cell>
            <Table.Summary.Cell index={7} align="right">
              {count(late)}
            </Table.Summary.Cell>
          </Table.Summary.Row>
        ) : null
      }
      columns={[
        {
          title: "Guard",
          render: (_, g) => (
            <div>
              <div className="font-medium">{g.guardName}</div>
              {g.guardCode ? <div className="text-xs text-gray-500">{g.guardCode}</div> : null}
            </div>
          ),
        },
        { title: "Days worked", align: "right", render: (_, g) => g.daysWorked },
        { title: "Days absent", align: "right", render: (_, g) => count(g.daysAbsent) },
        { title: "Reg hrs", align: "right", render: (_, g) => hours(g.regularHours) },
        { title: "OT hrs", align: "right", render: (_, g) => hours(g.overtimeHours) },
        { title: "ND hrs", align: "right", render: (_, g) => hours(g.nightDiffHours) },
        { title: "Holiday hrs", align: "right", render: (_, g) => hours(g.holidayHours) },
        { title: "Late (min)", align: "right", render: (_, g) => count(g.lateMinutes) },
      ]}
    />
  );
}
