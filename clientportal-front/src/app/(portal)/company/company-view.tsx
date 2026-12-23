"use client";

import { DownloadOutlined, EyeOutlined } from "@ant-design/icons";
import { Descriptions, Empty, Skeleton, Tag } from "antd";
import { PageHeader } from "@/components/page-header";
import { RowAction } from "@/components/row-action";
import { FitTable } from "@/components/fit-table";
import { useCompanyDocuments, useCompanyProfile } from "@/lib/queries";
import type { CompanyDocument } from "@/lib/types";

const STATUS = {
  Valid: { color: "green", label: "Valid" },
  ExpiringSoon: { color: "orange", label: "Expiring soon" },
  Expired: { color: "red", label: "Expired" },
  NoExpiry: { color: "default", label: "No expiry" },
} as const;

const KIND: Record<CompanyDocument["kind"], string> = {
  BusinessPermit: "Business permit",
  BirRegistration: "BIR registration",
  SecRegistration: "SEC registration",
  Certificate: "Certificate",
  Insurance: "Insurance",
  Other: "Other",
};

/** The agency's own details and the papers it shares with this client: permits, BIR and SEC registration, certificates. */
export function CompanyView() {
  const profile = useCompanyProfile();
  const documents = useCompanyDocuments();
  const p = profile.data;
  const details: { label: string; value: string | undefined }[] = [
    { label: "Name", value: p?.name },
    { label: "Registered name", value: p?.registeredName },
    { label: "Address", value: p?.address },
    { label: "Contact", value: p?.contact },
    { label: "Email", value: p?.email },
    { label: "Website", value: p?.website },
    { label: "TIN", value: p?.tin },
  ];

  return (
    <div className="cp-card p-4 sm:p-6">
      <PageHeader title="Company profile" description={<>Who we are, and the permits, registrations and certificates we share with you.</>} />

      {profile.isLoading ? (
        <Skeleton active paragraph={{ rows: 3 }} />
      ) : (
        <Descriptions bordered size="small" column={{ xs: 1, md: 2 }} className="mb-6">
          {details
            .filter((d) => d.value)
            .map((d) => (
              <Descriptions.Item key={d.label} label={d.label}>
                {d.value}
              </Descriptions.Item>
            ))}
        </Descriptions>
      )}

      <h2 className="mb-2 text-base font-semibold text-gray-900">Documents</h2>
      <FitTable<CompanyDocument>
        rowKey="id"
        size="small"
        loading={documents.isLoading}
        dataSource={documents.data ?? []}
        locale={{ emptyText: <Empty description="No documents shared with you yet." /> }}
        rowClassName={(d) => (d.status === "Expired" ? "bg-red-50" : d.status === "ExpiringSoon" ? "bg-orange-50" : "")}
        pagination={{ pageSize: 25, hideOnSinglePage: true }}
        columns={[
          { title: "Document", dataIndex: "title" },
          { title: "Type", render: (_, d) => KIND[d.kind] },
          { title: "Number", render: (_, d) => d.number ?? "—" },
          { title: "Expires", render: (_, d) => d.expiresOn ?? "—" },
          { title: "Status", render: (_, d) => <Tag color={STATUS[d.status].color}>{STATUS[d.status].label}</Tag> },
          {
            title: "Actions",
            align: "right",
            render: (_, d) => (
              <div className="flex justify-end gap-1">
                <RowAction title="View" icon={<EyeOutlined />} href={`/api/download/vault/company/documents/${d.id}/file?view=1`} target="_blank" rel="noopener noreferrer" />
                <RowAction title="Download" icon={<DownloadOutlined />} href={`/api/download/vault/company/documents/${d.id}/file`} />
              </div>
            ),
          },
        ]}
      />
    </div>
  );
}
