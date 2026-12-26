"use client";

import { ArrowLeftOutlined, CheckCircleOutlined, FilePdfOutlined } from "@ant-design/icons";
import { Alert, App, Button, Checkbox, Empty, Segmented, Tooltip } from "antd";
import dayjs from "dayjs";
import { useState } from "react";
import { FitTable } from "@/components/fit-table";
import { PageHeader } from "@/components/page-header";
import { PeriodSummaryTable, periodSummaryPdfUrl } from "@/components/period-summary-table";
import { ConcernList } from "@/components/concerns/concern-list";
import { DayDrawer } from "@/components/day-drawer/day-drawer";
import { P, can } from "@/lib/permissions";
import { useDtr, useSignOff } from "@/lib/queries";
import type { DayTarget, DtrPeriod, DtrRow, SessionUser } from "@/lib/types";
import { guardLink } from "../analytics/analytics-shared";
import { DTR_ROW_COLORS, dtrColumns, dtrRowClass } from "../time-logs/dtr-columns";
import { TimeLogsGrid } from "../time-logs/time-logs-grid";
import { PeriodStatusTag, deploymentLabel, periodSpan } from "./period-shared";

const PAGE_SIZE = 50;

type ReviewTab = "grid" | "days" | "totals" | "concerns";

const TABS: { value: ReviewTab; label: string }[] = [
  { value: "grid", label: "Hours per day" },
  { value: "days", label: "Time logs" },
  { value: "totals", label: "Totals per guard" },
];

/** One period: exactly the time logs the agency verified, to check, raise concerns on and sign off. */
export function PeriodReview({ period, me, opened, onOpen, onBack }: {
  period: DtrPeriod;
  me: SessionUser;
  /** The day open in the drawer. */
  opened: DayTarget | null;
  onOpen: (target: DayTarget | null) => void;
  onBack: () => void;
}) {
  const { message, modal } = App.useApp();
  const [tab, setTab] = useState<ReviewTab>("grid");
  const [commentedOnly, setCommentedOnly] = useState(false);
  const [page, setPage] = useState(1);

  const { from, to } = period;
  const range = { from, to, periodId: period.id };
  const logs = useDtr({ ...range, flagged: commentedOnly ? "true" : undefined, page, pageSize: PAGE_SIZE });
  const signOff = useSignOff();

  const waiting = period.status === "Verified";
  const { openDisputes, openComments } = period;
  const openConcerns = openDisputes + openComments;
  const canSignOff = can(me, P.timeLogsSignoff);
  const canComment = can(me, P.timeLogsReview);

  function confirmSignOff() {
    modal.confirm({
      title: "Sign off this period?",
      content: (
        <div className="flex flex-col gap-3">
          {openComments > 0 ? (
            <Alert
              type="warning"
              showIcon
              title={`${openComments} comment${openComments === 1 ? " is" : "s are"} still open. After you sign off, nobody can reply to ${openComments === 1 ? "it" : "them"}.`}
            />
          ) : null}
          <span>You confirm the time logs for {periodSpan(period)}. They will be used for billing and can no longer be reopened.</span>
        </div>
      ),
      okText: "Sign off",
      onOk: async () => {
        try {
          await signOff.mutateAsync(period.id);
          message.success("Period signed off.");
        } catch (e) {
          message.error(e instanceof Error ? e.message : "The request failed.");
        }
      },
    });
  }

  return (
    <div className="flex flex-col gap-4">
      {waiting ? (
        <Alert
          type="info"
          showIcon
          title={
            canSignOff
              ? period.signOffRequired
                ? "Check the hours, then sign off. This period can be billed once you do."
                : "Check the hours and sign off if they are correct. Billing does not wait for your sign-off."
              : "You can check this period, but someone with the sign-off permission has to sign it."
          }
          description={canComment ? "If something looks wrong, select the day and raise a concern. Your agency replies there, and corrects the period if it has to." : undefined}
        />
      ) : null}
      {waiting && openDisputes > 0 ? (
        <Alert
          type="warning"
          showIcon
          title={`${openDisputes} open dispute${openDisputes === 1 ? "" : "s"}. Close ${openDisputes === 1 ? "it" : "them"} before signing off.`}
          action={
            <Button size="small" onClick={() => setTab("concerns")}>
              View concerns
            </Button>
          }
        />
      ) : null}

      <div className="cp-card p-4 sm:p-6">
        <PageHeader
          title={periodSpan(period)}
          description={
            <div className="flex flex-wrap items-center gap-2">
              <PeriodStatusTag period={period} />
              <span>
                {deploymentLabel(period)} · Verified by {period.verifiedBy} on {dayjs(period.verifiedAt).format("MMM D, YYYY")}
              </span>
            </div>
          }
          actions={
            <>
              <Button icon={<ArrowLeftOutlined />} onClick={onBack}>
                All periods
              </Button>
              {period.released ? (
                <Button icon={<FilePdfOutlined />} href={periodSummaryPdfUrl(period)} target="_blank" rel="noopener noreferrer">
                  Print / PDF
                </Button>
              ) : null}
              {waiting && canSignOff ? (
                <Tooltip title={openDisputes > 0 ? "Close the open disputes first." : undefined}>
                  <Button type="primary" icon={<CheckCircleOutlined />} loading={signOff.isPending} disabled={openDisputes > 0} onClick={confirmSignOff}>
                    Sign off
                  </Button>
                </Tooltip>
              ) : null}
            </>
          }
        />

        <div className="mb-3 flex flex-wrap items-center gap-3">
          <div className="max-w-full overflow-x-auto">
            <Segmented<ReviewTab> value={tab} options={[...TABS, { value: "concerns", label: `Concerns${openConcerns > 0 ? ` (${openConcerns})` : ""}` }]} onChange={setTab} />
          </div>
          {tab === "days" ? (
            <Checkbox
              checked={commentedOnly}
              onChange={(e) => {
                setCommentedOnly(e.target.checked);
                setPage(1);
              }}
            >
              With open concerns only
            </Checkbox>
          ) : null}
        </div>

        {tab === "grid" ? <TimeLogsGrid from={from} to={to} periodId={period.id} onOpen={onOpen} /> : null}
        {tab === "concerns" ? <ConcernList periodId={period.id} canReview={canComment} onOpen={onOpen} /> : null}
        {tab === "totals" ? <PeriodSummaryTable periodId={period.id} /> : null}
        {tab === "days" ? (
          <>
            {logs.isError ? <Alert className="mb-3" type="error" showIcon title={logs.error instanceof Error ? logs.error.message : "The time logs could not be loaded."} /> : null}
            <FitTable<DtrRow>
              rowKey="id"
              size="middle"
              loading={logs.isFetching}
              dataSource={logs.data?.rows ?? []}
              className={DTR_ROW_COLORS}
              rowClassName={dtrRowClass}
              pagination={{ current: page, pageSize: PAGE_SIZE, total: logs.data?.total ?? 0, showSizeChanger: false, hideOnSinglePage: true, onChange: setPage }}
              locale={{ emptyText: <Empty description={commentedOnly ? "No time log has an open concern." : "No time logs in this period."} /> }}
              columns={dtrColumns({ guardHref: (r) => guardLink(r.guardId, { from, to }), onOpen: (r) => onOpen({ day: r.workDate, person: r.guardId }) })}
            />
          </>
        ) : null}
      </div>

      <DayDrawer target={opened} from={from} to={to} periodId={period.id} canReview={canComment && waiting} onOpen={onOpen} onClose={() => onOpen(null)} />
    </div>
  );
}
