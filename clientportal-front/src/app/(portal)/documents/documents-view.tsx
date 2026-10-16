"use client";

import { DownloadOutlined } from "@ant-design/icons";
import { Button, Drawer, Table, Tag } from "antd";
import { useState } from "react";
import { useGuardDocuments, useGuardRows } from "@/lib/queries";
import type { GuardDocument, GuardRow } from "@/lib/types";

const STATUS = {
  Valid: { color: "green", label: "Valid" },
  ExpiringSoon: { color: "orange", label: "Expiring soon" },
  Expired: { color: "red", label: "Expired" },
  NoExpiry: { color: "default", label: "No expiry" },
} as const;

export function DocumentsView() {
  const guards = useGuardRows();
  const [guard, setGuard] = useState<GuardRow | null>(null);
  const documents = useGuardDocuments(guard?.guardId ?? null);

  return (
    <div className="rounded-xl bg-white p-4 sm:p-6">
      <h1 className="m-0 mb-1 text-xl font-semibold">Guard documents</h1>
      <p className="mt-0 mb-4 text-sm text-gray-500">Licenses, clearances and certificates of the guards who work at your sites.</p>
      <Table<GuardRow>
        rowKey="guardId"
        size="small"
        loading={guards.isLoading}
        dataSource={guards.data ?? []}
        scroll={{ x: "max-content" }}
        pagination={{ pageSize: 25, hideOnSinglePage: true }}
        columns={[
          { title: "Code", dataIndex: "code" },
          { title: "Guard", dataIndex: "name" },
          { title: "Documents", dataIndex: "documents", align: "right" },
          { title: "Next expiry", render: (_, g) => g.nextExpiry ?? "—" },
          {
            title: "Alerts",
            render: (_, g) => (
              <div className="flex gap-1">
                {g.expired > 0 ? <Tag color="red">{g.expired} expired</Tag> : null}
                {g.expiringSoon > 0 ? <Tag color="orange">{g.expiringSoon} expiring</Tag> : null}
              </div>
            ),
          },
          {
            title: "",
            render: (_, g) => (
              <Button size="small" onClick={() => setGuard(g)}>
                View documents
              </Button>
            ),
          },
        ]}
      />

      <Drawer open={!!guard} onClose={() => setGuard(null)} size="large" title={guard ? guard.name : ""} destroyOnHidden>
        <Table<GuardDocument> scroll={{ x: "max-content" }}
          rowKey="id"
          size="small"
          loading={documents.isLoading}
          dataSource={documents.data ?? []}
          pagination={false}
          columns={[
            { title: "Document", dataIndex: "title" },
            { title: "Number", render: (_, d) => d.number ?? "—" },
            { title: "Expires", render: (_, d) => d.expiresOn ?? "—" },
            { title: "Status", render: (_, d) => <Tag color={STATUS[d.status].color}>{STATUS[d.status].label}</Tag> },
            {
              title: "",
              render: (_, d) => (
                <Button size="small" icon={<DownloadOutlined />} href={`/api/download/vault/documents/${d.id}/file`}>
                  Download
                </Button>
              ),
            },
          ]}
        />
      </Drawer>
    </div>
  );
}
