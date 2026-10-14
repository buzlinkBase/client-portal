"use client";

import { Table, Tag } from "antd";
import Link from "next/link";
import { useState } from "react";
import { INVOICE_STATUS, peso } from "@/lib/format";
import { useBalance, useInvoices } from "@/lib/queries";
import type { InvoiceSummary } from "@/lib/types";

export function InvoicesView() {
  const [page, setPage] = useState(1);
  const invoices = useInvoices(page);
  const balance = useBalance();

  return (
    <div className="flex flex-col gap-4">
      {balance.data ? (
        <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
          <Stat label="Total billed" value={peso(balance.data.billed)} />
          <Stat label="Paid" value={peso(balance.data.paid)} />
          <Stat label="Outstanding" value={peso(balance.data.outstanding)} />
          <Stat label="Overdue" value={peso(balance.data.overdue)} warn={balance.data.overdue > 0} />
        </div>
      ) : null}
      {balance.data && balance.data.credit > 0 ? (
        <div className="rounded-lg bg-white px-4 py-2 text-sm text-gray-600">You have {peso(balance.data.credit)} in unapplied payments, which will be applied to your next invoice.</div>
      ) : null}

      <div className="rounded-xl bg-white p-4 sm:p-6">
        <h1 className="m-0 mb-4 text-xl font-semibold">Invoices</h1>
        <Table<InvoiceSummary>
          rowKey="id"
          size="small"
          loading={invoices.isLoading || invoices.isFetching}
          dataSource={invoices.data?.rows ?? []}
          scroll={{ x: "max-content" }}
          pagination={{ current: page, pageSize: 20, total: invoices.data?.total ?? 0, showSizeChanger: false, onChange: setPage, hideOnSinglePage: true }}
          columns={[
            { title: "Invoice", render: (_, r) => <Link href={`/invoices/${r.id}`}>{r.number ?? "—"}</Link> },
            { title: "Period", render: (_, r) => `${r.periodFrom} → ${r.periodTo}` },
            { title: "Due", dataIndex: "dueDate" },
            { title: "Total", align: "right", render: (_, r) => peso(r.total) },
            { title: "Balance", align: "right", render: (_, r) => peso(r.balance) },
            {
              title: "Status",
              render: (_, r) => {
                const status = INVOICE_STATUS[r.displayStatus] ?? { color: "default", label: r.displayStatus };
                return (
                  <Tag color={status.color}>
                    {status.label}
                    {r.displayStatus === "Overdue" ? ` · ${r.daysOverdue}d` : ""}
                  </Tag>
                );
              },
            },
          ]}
        />
      </div>
    </div>
  );
}

function Stat({ label, value, warn }: { label: string; value: string; warn?: boolean }) {
  return (
    <div className="rounded-lg bg-white px-4 py-3">
      <div className="text-xs text-gray-500">{label}</div>
      <div className={`text-lg font-semibold ${warn ? "text-red-600" : ""}`}>{value}</div>
    </div>
  );
}
