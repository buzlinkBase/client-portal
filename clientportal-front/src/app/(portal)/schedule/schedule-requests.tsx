"use client";

import { App, Button, Empty, Popconfirm, Tag } from "antd";
import dayjs from "dayjs";
import { FitTable } from "@/components/fit-table";
import { dateSpan } from "@/lib/date-span";
import { useScheduleRequests, useWithdrawSchedule } from "@/lib/schedule-queries";
import type { ScheduleRequest } from "@/lib/types";

const STATUS: Record<ScheduleRequest["status"], { color: string; label: string }> = {
  ForApproval: { color: "orange", label: "Waiting for approval" },
  Approved: { color: "green", label: "Approved" },
  Declined: { color: "red", label: "Declined" },
  Withdrawn: { color: "default", label: "Withdrawn" },
};

/** What the signed-in person has sent, newest first. One still waiting can be changed or withdrawn. */
export function ScheduleRequests({ onEdit }: { onEdit: (request: ScheduleRequest) => void }) {
  const { message } = App.useApp();
  const requests = useScheduleRequests();
  const withdraw = useWithdrawSchedule();

  async function takeBack(id: string) {
    try {
      await withdraw.mutateAsync(id);
      message.success("Request withdrawn.");
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  }

  return (
    <FitTable<ScheduleRequest>
      rowKey="id"
      size="small"
      loading={requests.isLoading}
      dataSource={requests.data ?? []}
      pagination={{ pageSize: 10, hideOnSinglePage: true }}
      locale={{ emptyText: <Empty description="Nothing sent yet." /> }}
      columns={[
        { title: "Sent", render: (_, r) => dayjs(r.createdAt).format("MMM D, YYYY h:mm A") },
        { title: "Dates", render: (_, r) => (r.fromDate && r.toDate ? dateSpan(r.fromDate, r.toDate) : "–") },
        { title: "Guards", dataIndex: "people" },
        { title: "Days", dataIndex: "days" },
        { title: "Note", dataIndex: "note" },
        { title: "Status", render: (_, r) => <Tag color={STATUS[r.status].color}>{STATUS[r.status].label}</Tag> },
        { title: "Company comment", render: (_, r) => r.decisionNote },
        {
          title: "",
          align: "right",
          render: (_, r) =>
            r.status === "ForApproval" ? (
              <div className="flex justify-end gap-2">
                <Button size="small" type="primary" onClick={() => onEdit(r)}>
                  Edit
                </Button>
                <Popconfirm title="Withdraw this request?" onConfirm={() => takeBack(r.id)}>
                  <Button size="small">Withdraw</Button>
                </Popconfirm>
              </div>
            ) : null,
        },
      ]}
    />
  );
}
