"use client";

import { FilePdfOutlined } from "@ant-design/icons";
import { Alert, Button, Modal, Table } from "antd";
import dayjs from "dayjs";
import { usePeriodSummary } from "@/lib/queries";
import type { DtrPeriod, PeriodGuardLine } from "@/lib/types";

const hours = (n: number) => (n ? n.toFixed(2) : "—");
const count = (n: number) => (n ? String(n) : "—");

/** A period's printable summary; it opens in a new tab like every other printout. */
export const periodSummaryPdfUrl = (p: DtrPeriod) => `/api/download/dtr-periods/${p.id}/summary.pdf`;

/**
 * A verified period's hours per guard, on screen: days and hours together, so it can be checked before it is signed off or billed. The printable
 * copy is offered only once the agency's rules release the period (signed off, or verified where sign-off is not required).
 */
export function PeriodSummaryModal({ period, onClose }: { period: DtrPeriod | null; onClose: () => void }) {
  const summary = usePeriodSummary(period?.id ?? null);
  const data = summary.data;
  // The list's period follows a sign-off at once; the summary's own copy may be a moment behind.
  const released = period?.released ?? false;

  const daysWorked = data?.guards.reduce((sum, g) => sum + g.daysWorked, 0) ?? 0;
  const daysAbsent = data?.guards.reduce((sum, g) => sum + g.daysAbsent, 0) ?? 0;
  const late = data?.guards.reduce((sum, g) => sum + g.lateMinutes, 0) ?? 0;

  return (
    <Modal
      title={period ? `Time logs ${dayjs(period.from).format("MMM D")} – ${dayjs(period.to).format("MMM D, YYYY")}` : ""}
      open={!!period}
      onCancel={onClose}
      width={900}
      destroyOnHidden
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          {period && released ? (
            <Button icon={<FilePdfOutlined />} href={periodSummaryPdfUrl(period)} target="_blank" rel="noopener noreferrer">
              Print / PDF
            </Button>
          ) : null}
          <Button type="primary" onClick={onClose}>
            Close
          </Button>
        </div>
      }
    >
      {period && !released ? (
        <Alert
          className="mb-3"
          type="info"
          showIcon
          title="The printable copy is available once this period is signed off."
          description="You can review the hours below now."
        />
      ) : null}
      <p className="mt-0 mb-3 text-sm text-gray-500">
        {data ? `${data.clientName}${data.siteName ? ` · ${data.siteName}` : ""}. ` : ""}
        Days and hours per guard over the verified time logs.
      </p>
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
    </Modal>
  );
}
