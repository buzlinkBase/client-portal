"use client";

import { DownloadOutlined, EyeOutlined, FolderOpenOutlined, SearchOutlined } from "@ant-design/icons";
import { Button, Drawer, Empty, Input, Segmented, Table, Tag } from "antd";
import { useMemo, useState } from "react";
import { PageHeader } from "@/components/page-header";
import { RowAction } from "@/components/row-action";
import { useGuardDocuments, useGuardRows } from "@/lib/queries";
import type { GuardDocument, GuardRow } from "@/lib/types";
import { useUrlFilters } from "@/lib/use-url-filters";
import { FitTable } from "@/components/fit-table";

const STATUS = {
  Valid: { color: "green", label: "Valid" },
  ExpiringSoon: { color: "orange", label: "Expiring soon" },
  Expired: { color: "red", label: "Expired" },
  NoExpiry: { color: "default", label: "No expiry" },
} as const;

const DEFAULTS = { q: "", status: "all" };

const matchesStatus = (g: GuardRow, status: string) =>
  status === "expired" ? g.expired > 0 : status === "expiring" ? g.expiringSoon > 0 : status === "ok" ? g.expired === 0 && g.expiringSoon === 0 : true;

export function DocumentsView() {
  const guards = useGuardRows();
  const [guard, setGuard] = useState<GuardRow | null>(null);
  const documents = useGuardDocuments(guard?.guardId ?? null);
  const { values, set, clear, active } = useUrlFilters(DEFAULTS);

  const rows = useMemo(() => {
    const term = values.q.trim().toLowerCase();
    return (guards.data ?? []).filter((g) => matchesStatus(g, values.status) && (!term || `${g.code} ${g.name}`.toLowerCase().includes(term)));
  }, [guards.data, values.q, values.status]);

  const count = (status: string) => (guards.data ?? []).filter((g) => matchesStatus(g, status)).length;

  return (
    <div className="cp-card p-4 sm:p-6">
      <PageHeader
        title="Guard documents"
        description={<>Licenses, clearances and certificates of the guards who work at your properties.</>}
        actions={
          <>
            <Button icon={<DownloadOutlined />} href="/api/export/documents">
              Export CSV
            </Button>
          </>
        }
      />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Input
          allowClear
          className="max-w-xs"
          prefix={<SearchOutlined />}
          placeholder="Search guard name or code"
          value={values.q}
          onChange={(e) => set({ q: e.target.value })}
        />
        <Segmented
          value={values.status}
          onChange={(status) => set({ status: String(status) })}
          options={[
            { value: "all", label: "All" },
            { value: "expired", label: `Expired (${count("expired")})` },
            { value: "expiring", label: `Expiring soon (${count("expiring")})` },
            { value: "ok", label: "In order" },
          ]}
        />
        <Button disabled={!active} onClick={clear}>
          Clear filters
        </Button>
      </div>
      <FitTable<GuardRow>
        rowKey="guardId"
        size="small"
        loading={guards.isLoading}
        dataSource={rows}
        locale={{
          emptyText: (
            <Empty description={active ? "No guards match these filters." : "No guards yet."}>
              {active ? <Button onClick={clear}>Clear filters</Button> : null}
            </Empty>
          ),
        }}
        rowClassName={(g) => (g.expired > 0 ? "bg-red-50" : g.expiringSoon > 0 ? "bg-orange-50" : "")}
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
            title: "Actions",
            align: "right",
            render: (_, g) => <RowAction title="View documents" icon={<FolderOpenOutlined />} onClick={() => setGuard(g)} />,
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
              title: "Actions",
              align: "right",
              render: (_, d) =>
                d.fileName ? (
                  <div className="flex justify-end gap-1">
                    <RowAction title="View" icon={<EyeOutlined />} href={`/api/download/vault/documents/${d.id}/file?view=1`} target="_blank" rel="noopener noreferrer" />
                    <RowAction title="Download" icon={<DownloadOutlined />} href={`/api/download/vault/documents/${d.id}/file`} />
                  </div>
                ) : (
                  <RowAction title="No file attached" icon={<DownloadOutlined />} disabled />
                ),
            },
          ]}
        />
      </Drawer>
    </div>
  );
}
