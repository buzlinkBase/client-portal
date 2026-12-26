"use client";

import { EyeOutlined, FilePdfOutlined } from "@ant-design/icons";
import { Alert, Button, Empty, Spin, Tabs, Tag } from "antd";
import dayjs from "dayjs";
import { FitTable } from "@/components/fit-table";
import { PageHeader } from "@/components/page-header";
import { periodSummaryPdfUrl } from "@/components/period-summary-table";
import { RowAction } from "@/components/row-action";
import { usePeriods } from "@/lib/queries";
import type { DtrPeriod, SessionUser } from "@/lib/types";
import { useUrlFilters } from "@/lib/use-url-filters";
import { PeriodReview } from "./period-review";
import { PeriodStatusTag, deploymentLabel, periodSpan } from "./period-shared";

/**
 * Where the client verifies its DTR: each period the agency verified waits here to be checked and signed off, which releases it for
 * billing where the agency requires it. The open period is in the address, so a notification leads straight to it.
 */
export function DtrVerificationView({ me }: { me: SessionUser }) {
  const periods = usePeriods();
  const { values, set } = useUrlFilters({ tab: "waiting", period: "", day: "", person: "" });

  const all = periods.data ?? [];
  const waiting = all.filter((p) => p.status === "Verified");
  const signed = all.filter((p) => p.status === "SignedOff");
  // Looked up from the list, so the open period follows its sign-off as it happens.
  const open = values.period ? all.find((p) => p.id === values.period) : undefined;

  if (values.period && periods.isLoading)
    return (
      <div className="cp-card flex justify-center p-12">
        <Spin />
      </div>
    );
  if (open) return <PeriodReview key={open.id} period={open} me={me} opened={values.day ? { day: values.day, person: values.person || undefined } : null} onOpen={(t) => set({ day: t?.day ?? "", person: t?.person ?? "" })} onBack={() => set({ period: "", day: "", person: "" })} />;

  const table = (rows: DtrPeriod[], emptyText: string) => (
    <FitTable<DtrPeriod>
      rowKey="id"
      size="middle"
      loading={periods.isLoading}
      dataSource={rows}
      pagination={{ pageSize: 20, hideOnSinglePage: true }}
      locale={{ emptyText: <Empty description={emptyText} /> }}
      columns={[
        { title: "Period", render: (_, p) => <span className="font-medium">{periodSpan(p)}</span> },
        { title: "Deployment", render: (_, p) => deploymentLabel(p) },
        {
          title: "Status",
          render: (_, p) => (
            <div className="flex flex-wrap gap-1">
              <PeriodStatusTag period={p} />
              {p.openDisputes > 0 ? <Tag color="red">{p.openDisputes} open dispute{p.openDisputes === 1 ? "" : "s"}</Tag> : null}
              {p.openComments > 0 ? <Tag color="gold">{p.openComments} open comment{p.openComments === 1 ? "" : "s"}</Tag> : null}
            </div>
          ),
        },
        { title: "Verified by agency", render: (_, p) => `${p.verifiedBy} · ${dayjs(p.verifiedAt).format("MMM D, YYYY")}` },
        {
          title: "Actions",
          align: "right",
          fixed: "right",
          render: (_, p) => (
            <div className="flex justify-end gap-2">
              {p.status === "Verified" ? (
                <Button size="small" type="primary" onClick={() => set({ period: p.id })}>
                  Review
                </Button>
              ) : (
                <RowAction title="View" icon={<EyeOutlined />} onClick={() => set({ period: p.id })} />
              )}
              {p.released ? <RowAction title="Print / PDF" icon={<FilePdfOutlined />} href={periodSummaryPdfUrl(p)} target="_blank" rel="noopener noreferrer" /> : null}
            </div>
          ),
        },
      ]}
    />
  );

  return (
    <div className="flex flex-col gap-4">
      {periods.isError ? <Alert type="error" showIcon title={periods.error instanceof Error ? periods.error.message : "The periods could not be loaded."} /> : null}
      {values.period && periods.isSuccess ? (
        <Alert
          type="warning"
          showIcon
          closable={{ onClose: () => set({ period: "", day: "", person: "" }) }}
          title="That period is no longer here. Your agency may have reopened it to make corrections; it comes back once they verify it again."
        />
      ) : null}
      <div className="cp-card p-4 sm:p-6">
        <PageHeader title="DTR verification" description="Check the time logs your agency has verified, then sign them off for billing." />
        <Tabs
          activeKey={values.tab}
          onChange={(tab) => set({ tab })}
          items={[
            {
              key: "waiting",
              label: (
                <span>
                  Waiting for you {waiting.length > 0 ? <Tag color="blue">{waiting.length}</Tag> : null}
                </span>
              ),
              children: table(waiting, "Nothing to verify. A period appears here once your agency has verified its time logs."),
            },
            { key: "signed", label: "Signed off", children: table(signed, "No period is signed off yet.") },
          ]}
        />
      </div>
    </div>
  );
}
