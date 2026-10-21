"use client";

import { App, Button, Drawer, Input, Table, Tag } from "antd";
import dayjs from "dayjs";
import Link from "next/link";
import { useState } from "react";
import { peso } from "@/lib/format";
import { useCommentDispute, useDispute, useDisputes } from "@/lib/queries";
import type { DisputeResolution, DisputeStatus, DisputeSummary } from "@/lib/types";

const STATUS: Record<DisputeStatus, { color: string; label: string }> = {
  Open: { color: "red", label: "Open" },
  UnderReview: { color: "orange", label: "Being reviewed" },
  Resolved: { color: "green", label: "Resolved" },
  Declined: { color: "default", label: "Declined" },
};

// How the agency settled it, in the client's terms.
const RESOLUTION: Record<DisputeResolution, string> = {
  Declined: "Declined",
  NoChange: "Accepted, no change in amount",
  CreditMemo: "Credited (credit memo)",
  DebitMemo: "Charged (debit memo)",
  NextCycleAdjustment: "Adjusted in your next billing",
  VoidAndRebill: "Invoice cancelled and billed again",
};

export function DisputesView({ canReply }: { canReply: boolean }) {
  const { message } = App.useApp();
  const disputes = useDisputes();
  const [openId, setOpenId] = useState<string | null>(null);
  const detail = useDispute(openId);
  const comment = useCommentDispute();
  const [text, setText] = useState("");

  const d = detail.data;
  const closed = d?.summary.status === "Resolved" || d?.summary.status === "Declined";

  async function send() {
    if (!openId || !text.trim()) return;
    try {
      await comment.mutateAsync({ id: openId, body: text });
      setText("");
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  }

  return (
    <div className="rounded-xl bg-white p-4 sm:p-6">
      <h1 className="m-0 mb-1 text-xl font-semibold">Billing disputes</h1>
      <p className="mt-0 mb-4 text-sm text-gray-500">
        To dispute part of an invoice, open the invoice and choose &ldquo;Dispute this invoice&rdquo;.
      </p>
      <Table<DisputeSummary>
        rowKey="id"
        size="small"
        loading={disputes.isLoading}
        dataSource={disputes.data ?? []}
        scroll={{ x: "max-content" }}
        pagination={{ pageSize: 20, hideOnSinglePage: true }}
        columns={[
          { title: "Invoice", render: (_, r) => <Link href={`/invoices/${r.invoiceId}`}>{r.invoiceNumber}</Link> },
          { title: "Amount", align: "right", render: (_, r) => peso(r.disputedAmount) },
          { title: "Reason", dataIndex: "reason", ellipsis: true },
          { title: "Raised", render: (_, r) => dayjs(r.createdAt).format("MMM D, YYYY") },
          { title: "Status", render: (_, r) => <Tag color={STATUS[r.status].color}>{STATUS[r.status].label}</Tag> },
          {
            title: "Answer",
            render: (_, r) =>
              r.resolution ? RESOLUTION[r.resolution] : r.dueBy ? <span className="text-xs text-gray-500">Expected by {dayjs(r.dueBy).format("MMM D")}</span> : null,
          },
          {
            title: "",
            render: (_, r) => (
              <Button size="small" onClick={() => setOpenId(r.id)}>
                Open
              </Button>
            ),
          },
        ]}
      />

      <Drawer open={!!openId} onClose={() => setOpenId(null)} size="large" title={d ? `Dispute — invoice ${d.summary.invoiceNumber}` : "Dispute"} destroyOnHidden>
        {d ? (
          <div className="flex flex-col gap-4">
            <div className="flex flex-wrap items-center gap-2">
              <Tag color={STATUS[d.summary.status].color}>{STATUS[d.summary.status].label}</Tag>
              <b>{peso(d.summary.disputedAmount)}</b>
            </div>
            <div className="rounded border border-gray-100 p-3 text-sm">
              {d.lineDescription ? <div className="text-gray-500">About: {d.lineDescription}</div> : null}
              {d.summary.timeLogLabel ? <div className="text-gray-500">Time log: {d.summary.timeLogLabel}</div> : null}
              {d.summary.reason}
            </div>
            <div className="flex flex-col gap-2">
              {d.comments.map((c) => (
                <div key={c.id} className={`rounded p-2 text-sm ${c.fromAgency ? "bg-[#e8f6f2]" : "bg-gray-50"}`}>
                  <b>{c.author}</b>{" "}
                  <span className="text-xs text-gray-500">
                    {c.fromAgency ? "agency" : "you"} · {dayjs(c.at).format("MMM D, h:mm A")}
                  </span>
                  <div>{c.body}</div>
                </div>
              ))}
            </div>
            {closed ? (
              d.summary.outcome ? (
                <div className="rounded bg-gray-50 p-3 text-sm">
                  {d.summary.resolution ? <div className="mb-1 font-semibold">{RESOLUTION[d.summary.resolution]}</div> : null}
                  {d.summary.outcome}
                </div>
              ) : null
            ) : canReply ? (
              <div className="flex flex-col gap-2">
                <Input.TextArea rows={3} maxLength={2000} value={text} placeholder="Add more information or reply to the agency" onChange={(e) => setText(e.target.value)} />
                <Button type="primary" className="self-start" loading={comment.isPending} disabled={!text.trim()} onClick={send}>
                  Send
                </Button>
              </div>
            ) : null}
          </div>
        ) : null}
      </Drawer>
    </div>
  );
}
