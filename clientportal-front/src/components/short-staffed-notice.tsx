"use client";

import { Alert, Button, Modal, Table } from "antd";
import dayjs from "dayjs";
import { useMemo, useState } from "react";
import { dateSpan } from "@/lib/date-span";
import { useHeadcount, usePosting } from "@/lib/queries";
import type { HeadcountRow } from "@/lib/types";

const missing = (row: HeadcountRow) => row.required - row.actual;

/**
 * Warns of shifts where fewer guards clocked in than were due, with the list one click away. Only days up to the latest posted one count:
 * later days have no time logs yet, so every shift on them would look empty.
 */
export function ShortStaffedNotice({ from, to, siteId }: { from: string; to: string; siteId?: string }) {
  const [open, setOpen] = useState(false);
  const headcount = useHeadcount({ from, to, siteId }).data;
  const through = usePosting({ from, to }).data?.postedThrough;

  const short = useMemo(
    () => (through ? (headcount ?? []).filter((h) => h.status === "Short" && !dayjs(h.workDate).isAfter(through, "day")) : []),
    [headcount, through],
  );
  if (short.length === 0) return null;

  const guards = short.reduce((sum, h) => sum + missing(h), 0);
  const days = new Set(short.map((h) => h.workDate)).size;

  return (
    <>
      <Alert
        type="warning"
        showIcon
        title={
          <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
            <div>
              <span className="font-semibold">
                {short.length} short-staffed shift{short.length === 1 ? "" : "s"}
              </span>
              <span className="block text-sm">
                Fewer guards clocked in than were due on {days} day{days === 1 ? "" : "s"}.
              </span>
            </div>
            <Button size="small" onClick={() => setOpen(true)}>
              View shifts
            </Button>
          </div>
        }
      />
      <Modal title="Short-staffed shifts" open={open} onCancel={() => setOpen(false)} footer={null} width={760} destroyOnHidden>
        <p className="mt-0 mb-3 text-sm text-gray-500">
          {dateSpan(from, to)} · {guards} guard-shift{guards === 1 ? "" : "s"} not filled
        </p>
        <Table<HeadcountRow>
          rowKey={(h) => `${h.workDate}|${h.postId}|${h.shiftName}`}
          size="small"
          dataSource={short}
          pagination={{ pageSize: 10, hideOnSinglePage: true, showSizeChanger: false }}
          scroll={{ x: "max-content" }}
          columns={[
            {
              title: "Date",
              render: (_, h) => <span className="whitespace-nowrap">{dayjs(h.workDate).format("ddd, MMM D")}</span>,
              sorter: (a, b) => a.workDate.localeCompare(b.workDate),
            },
            {
              title: "Post location",
              render: (_, h) => (
                <div>
                  <div className="font-medium">{h.postName}</div>
                  {h.siteName !== h.postName ? <div className="text-xs text-gray-500">{h.siteName}</div> : null}
                </div>
              ),
            },
            { title: "Shift", dataIndex: "shiftName" },
            { title: "Due", dataIndex: "required", align: "right" },
            { title: "Clocked in", dataIndex: "actual", align: "right" },
            {
              title: "Missing",
              align: "right",
              render: (_, h) => <span className="font-semibold text-orange-600">{missing(h)}</span>,
              sorter: (a, b) => missing(a) - missing(b),
            },
          ]}
        />
      </Modal>
    </>
  );
}
