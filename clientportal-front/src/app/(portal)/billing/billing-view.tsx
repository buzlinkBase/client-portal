"use client";

import {
  CheckOutlined,
  CloseOutlined,
  DeleteOutlined,
  DownloadOutlined,
  EditOutlined,
  EyeOutlined,
  FileExcelOutlined,
  FilePdfOutlined,
  ReloadOutlined,
  SearchOutlined,
  UploadOutlined,
  WarningOutlined,
} from "@ant-design/icons";
import { Alert, App, Button, Descriptions, Drawer, Empty, Input, InputNumber, Modal, Segmented, Spin, Table, Tabs, Tag } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import { useMemo, useRef, useState } from "react";
import { PageHeader } from "@/components/page-header";
import { PaymentProofs } from "@/components/payment-proofs";
import { RowAction } from "@/components/row-action";
import { SignatureDialog } from "@/components/signature-dialog";
import { SignatureImage } from "@/components/signature-image";
import { MobileRangePicker } from "@/components/mobile-range-picker";
import { peso } from "@/lib/format";
import { P, can } from "@/lib/permissions";
import { useBill, useBillSignoffs, useBillingSummary, useBills, useDecideSignoff, useMySignoffs, usePortalPayment, usePortalPayments, useRemoveCertificate, useReplyDispute, useStatement, useUploadCertificate, useWithdrawDispute } from "@/lib/queries";
import type { BillSettlement, DisputeState, PaymentMethod, PortalBill, PortalBillSignoff, PortalDispute, PortalPayment, SessionUser, SignoffStatus, StatementView } from "@/lib/types";
import { useUrlFilters } from "@/lib/use-url-filters";
import { FitTable } from "@/components/fit-table";

const DATE = "YYYY-MM-DD";

const SETTLEMENT: Record<BillSettlement, { color: string; label: string }> = {
  Unpaid: { color: "default", label: "Unpaid" },
  PartiallyPaid: { color: "blue", label: "Partly paid" },
  Paid: { color: "green", label: "Paid" },
  Overpaid: { color: "purple", label: "Paid over" },
};

const METHOD: Record<PaymentMethod, string> = {
  Cash: "Cash",
  Check: "Check",
  BankTransfer: "Bank transfer",
  OnlinePayment: "Online payment",
  BirCertificate: "BIR 2307",
  Other: "Other",
};

const SIGNOFF: Record<SignoffStatus, { color: string; label: string }> = {
  Pending: { color: "default", label: "Waiting" },
  Approved: { color: "green", label: "Approved" },
  Rejected: { color: "red", label: "Not approved" },
  Disputed: { color: "orange", label: "Disputed" },
};

const DISPUTE_STATE: Record<DisputeState, { color: string; label: string }> = {
  Open: { color: "orange", label: "Open" },
  Resolved: { color: "green", label: "Settled" },
  Declined: { color: "red", label: "Bill stands" },
  Withdrawn: { color: "default", label: "Withdrawn" },
};

const BUCKETS = [
  { key: "current", label: "Not yet due" },
  { key: "days1To30", label: "1-30 days late" },
  { key: "days31To60", label: "31-60 days late" },
  { key: "days61To90", label: "61-90 days late" },
  { key: "over90", label: "Over 90 days late" },
] as const;

const DEFAULTS = { tab: "bills", show: "all", q: "" };

const day = (d: string) => dayjs(d).format("MMM D, YYYY");
const period = (from: string, to: string) => `${dayjs(from).format("MMM D")} – ${dayjs(to).format("MMM D, YYYY")}`;

/** Opens a server file (a bill, a statement) in a new tab: PDFs show there, Excel files download. */
const fileUrl = (path: string, query?: Record<string, string>) => `/api/download/${path}${query ? `?${new URLSearchParams(query)}` : ""}`;

const matchesShow = (b: PortalBill, show: string) =>
  show === "open" ? b.balance > 0 : show === "overdue" ? b.daysOverdue > 0 : show === "paid" ? b.balance <= 0 : true;

export function BillingView({ me }: { me: SessionUser }) {
  const summary = useBillingSummary();
  const bills = useBills();
  const signoffs = useMySignoffs();
  const waiting = signoffs.data ?? [];
  const canDownload = can(me, P.invoicesDownload);
  const canSeePayments = can(me, P.paymentsView);
  const { values, set } = useUrlFilters(DEFAULTS);
  const [openId, setOpenId] = useState<string | null>(null);

  const rows = useMemo(() => {
    const term = values.q.trim().toLowerCase();
    return (bills.data ?? []).filter(
      (b) => matchesShow(b, values.show) && (!term || `${b.siNo ?? ""} ${b.referenceNo ?? ""} ${b.label}`.toLowerCase().includes(term)),
    );
  }, [bills.data, values.q, values.show]);
  const count = (show: string) => (bills.data ?? []).filter((b) => matchesShow(b, show)).length;
  const s = summary.data;
  const filtersActive = values.show !== "all" || values.q !== "";

  const tabs = [
    {
      key: "bills",
      label: "Bills",
      children: (
        <div className="flex flex-col gap-3">
          <div className="flex flex-wrap items-center gap-2">
            <Input
              allowClear
              className="max-w-xs"
              prefix={<SearchOutlined />}
              placeholder="Search SI/BS no., reference or bill"
              value={values.q}
              onChange={(e) => set({ q: e.target.value })}
            />
            <Segmented
              value={values.show}
              onChange={(show) => set({ show: String(show) })}
              options={[
                { value: "all", label: "All" },
                { value: "open", label: `To pay (${count("open")})` },
                { value: "overdue", label: `Overdue (${count("overdue")})` },
                { value: "paid", label: "Paid" },
              ]}
            />
            <Button disabled={!filtersActive} onClick={() => set({ show: "all", q: "" })}>
              Clear filters
            </Button>
          </div>
          <FitTable<PortalBill>
            rowKey="id"
            size="small"
            loading={bills.isLoading}
            dataSource={rows}
            pagination={{ pageSize: 25, hideOnSinglePage: true }}
            rowClassName={(b) => (b.daysOverdue > 0 ? "bg-red-50" : "")}
            locale={{
              emptyText: (
                <Empty description={filtersActive ? "No bills match these filters." : "No bills yet. They appear here once the agency issues them."} />
              ),
            }}
            columns={[
              { title: "SI/BS no.", render: (_, b) => b.siNo ?? "—" },
              {
                title: "Bill",
                render: (_, b) => (
                  <div>
                    <div>{b.label}</div>
                    <div className="text-xs text-gray-500">{period(b.periodFrom, b.periodTo)}</div>
                  </div>
                ),
              },
              { title: "Bill date", render: (_, b) => day(b.billDate) },
              { title: "Due date", render: (_, b) => day(b.dueDate) },
              { title: "Amount due", align: "right", render: (_, b) => peso(b.amountDue) },
              { title: "Balance", align: "right", render: (_, b) => <strong>{peso(b.balance)}</strong> },
              {
                title: "Status",
                render: (_, b) => (
                  <div className="flex flex-wrap gap-1">
                    <Tag color={SETTLEMENT[b.settlement].color}>{SETTLEMENT[b.settlement].label}</Tag>
                    {b.daysOverdue > 0 ? <Tag color="red">{b.daysOverdue} days overdue</Tag> : null}
                    {b.disputed ? <Tag color="orange">Disputed</Tag> : null}
                  </div>
                ),
              },
              {
                title: "Actions",
                align: "right",
                fixed: "right",
                render: (_, b) => (
                  <div className="flex justify-end gap-1">
                    <RowAction title="View" icon={<EyeOutlined />} onClick={() => setOpenId(b.id)} />
                    {canDownload ? (
                      <>
                        <RowAction title="PDF" icon={<FilePdfOutlined />} href={fileUrl(`billing/bills/${b.id}/bill.pdf`)} target="_blank" rel="noopener" />
                        <RowAction title="Excel" icon={<FileExcelOutlined />} href={fileUrl(`billing/bills/${b.id}/bill.xlsx`)} />
                      </>
                    ) : null}
                  </div>
                ),
              },
            ]}
          />
        </div>
      ),
    },
    ...(waiting.length > 0
      ? [{ key: "approvals", label: `Awaiting my approval (${waiting.length})`, children: <ApprovalsTab rows={waiting} canDownload={canDownload} onView={setOpenId} /> }]
      : []),
    ...(canSeePayments ? [{ key: "payments", label: "Payments", children: <PaymentsTab /> }] : []),
    { key: "statement", label: "Statement of account", children: <StatementTab canDownload={canDownload} /> },
  ];

  return (
    <div className="flex flex-col gap-4">
      {waiting.length > 0 ? (
        <Alert
          type="info"
          showIcon
          title={`${waiting.length} bill${waiting.length === 1 ? " is" : "s are"} waiting for your approval.`}
          action={
            <Button size="small" onClick={() => set({ tab: "approvals" })}>
              Review
            </Button>
          }
        />
      ) : null}
      {s && s.overdue > 0 ? (
        <Alert
          type="error"
          showIcon
          icon={<WarningOutlined />}
          title={`${peso(s.overdue)} is overdue on ${s.overdueBills} bill${s.overdueBills === 1 ? "" : "s"}.`}
          description="Please settle it, or contact the agency if a bill needs correcting."
        />
      ) : null}

      <div className="cp-card p-4 sm:p-6">
        <PageHeader
          title="Billing"
          description={<>The bills the agency issued to you, what is left to pay, and your statement of account.</>}
          actions={
            <>
              <Button
                icon={<ReloadOutlined />}
                loading={summary.isFetching || bills.isFetching || signoffs.isFetching}
                onClick={() => {
                  void summary.refetch();
                  void bills.refetch();
                  void signoffs.refetch();
                }}
              >
                Refresh
              </Button>
            </>
          }
        />

        {summary.isLoading ? <Spin /> : null}
        {s ? (
          <div className="mb-4 grid grid-cols-2 gap-3 lg:grid-cols-4">
            <Figure label="Balance due" value={peso(s.balance)} strong />
            <Figure label="Overdue" value={peso(s.overdue)} danger={s.overdue > 0} />
            <Figure label="Bills to pay" value={String(s.openBills)} />
            <Figure label="Next due date" value={s.nextDue ? day(s.nextDue) : "—"} />
          </div>
        ) : null}
        {s && s.owed.total > 0 ? (
          <div className="mb-4 grid grid-cols-2 gap-2 rounded-lg border border-gray-100 bg-canvas p-3 sm:grid-cols-5">
            {BUCKETS.map((b) => (
              <div key={b.key}>
                <div className="text-xs text-gray-500">{b.label}</div>
                <div className={b.key === "over90" && s.owed.over90 > 0 ? "font-semibold text-red-600" : "font-medium"}>{peso(s.owed[b.key])}</div>
              </div>
            ))}
          </div>
        ) : null}
        {s && s.credits > 0 ? (
          <p className="mb-4 text-sm text-gray-600">{peso(s.credits)} you paid is not applied to a bill yet; it lowers your balance.</p>
        ) : null}

        <Tabs activeKey={values.tab === "approvals" && waiting.length === 0 ? "bills" : values.tab} onChange={(tab) => set({ tab })} items={tabs} />
      </div>

      <BillDrawer id={openId} canDownload={canDownload} onClose={() => setOpenId(null)} />
    </div>
  );
}

function Figure({ label, value, strong, danger }: { label: string; value: string; strong?: boolean; danger?: boolean }) {
  return (
    <div className="rounded-lg border border-gray-100 p-3">
      <div className="text-xs text-gray-500">{label}</div>
      <div className={`text-lg ${strong ? "font-semibold" : "font-medium"} ${danger ? "text-red-600" : ""}`}>{value}</div>
    </div>
  );
}

/** One bill: its lines and amounts, the payments applied to it and its memos. */
function BillDrawer({ id, canDownload, onClose }: { id: string | null; canDownload: boolean; onClose: () => void }) {
  const detail = useBill(id);
  const d = detail.data;

  return (
    <Drawer open={!!id} onClose={onClose} size="large" title={d ? `Bill ${d.bill.siNo ?? ""}` : "Bill"} destroyOnHidden>
      {detail.isLoading ? <Spin /> : null}
      {d ? (
        <div className="flex flex-col gap-4">
          <div className="text-sm text-gray-600">
            {d.bill.label} · {period(d.bill.periodFrom, d.bill.periodTo)} · billed {day(d.bill.billDate)} · due {day(d.bill.dueDate)}
          </div>
          {canDownload ? (
            <div className="flex gap-2">
              <Button icon={<FilePdfOutlined />} href={fileUrl(`billing/bills/${d.bill.id}/bill.pdf`)} target="_blank" rel="noopener">
                Open PDF
              </Button>
              <Button icon={<FileExcelOutlined />} href={fileUrl(`billing/bills/${d.bill.id}/bill.xlsx`)}>
                Excel
              </Button>
            </div>
          ) : null}
          <Table
            rowKey="label"
            size="small"
            pagination={false}
            dataSource={d.lines}
            scroll={{ x: "max-content" }}
            columns={[
              { title: "Line", dataIndex: "label" },
              { title: "Personnel", dataIndex: "headcount", align: "right" },
              { title: "Rate", align: "right", render: (_, l) => peso(l.rate) },
              { title: "Amount", align: "right", render: (_, l) => peso(l.gross) },
            ]}
          />
          <div className="grid grid-cols-2 gap-x-6 gap-y-1 text-sm">
            <span className="text-gray-500">Amount to personnel</span>
            <span className="text-right">{peso(d.base)}</span>
            <span className="text-gray-500">Agency fee</span>
            <span className="text-right">{peso(d.agencyFee)}</span>
            <span className="text-gray-500">VAT</span>
            <span className="text-right">{peso(d.vat)}</span>
            <span className="text-gray-500">Gross billing</span>
            <span className="text-right">{peso(d.gross)}</span>
            <span className="text-gray-500">Less withholding tax</span>
            <span className="text-right">({peso(d.withholding)})</span>
            <span className="font-semibold">Amount due</span>
            <span className="text-right font-semibold">{peso(d.bill.amountDue)}</span>
            {d.bill.credits > 0 ? (
              <>
                <span className="text-gray-500">Less credit memos</span>
                <span className="text-right">({peso(d.bill.credits)})</span>
              </>
            ) : null}
            {d.bill.debits > 0 ? (
              <>
                <span className="text-gray-500">Add debit memos</span>
                <span className="text-right">{peso(d.bill.debits)}</span>
              </>
            ) : null}
            <span className="text-gray-500">Paid</span>
            <span className="text-right">({peso(d.bill.paid)})</span>
            <span className="font-semibold">Balance</span>
            <span className="text-right font-semibold">{peso(d.bill.balance)}</span>
          </div>

          <SignoffList id={d.bill.id} />

          <DisputeSection disputes={d.disputes ?? []} />

          <div>
            <h3 className="mb-2 text-sm font-semibold">Payments applied</h3>
            {d.payments.length === 0 ? (
              <p className="m-0 text-sm text-gray-500">No payment applied yet.</p>
            ) : (
              <Table
                rowKey={(p) => `${p.date}-${p.reference}`}
                size="small"
                pagination={false}
                dataSource={d.payments}
                columns={[
                  { title: "Date", render: (_, p) => day(p.date) },
                  { title: "Reference", dataIndex: "reference" },
                  { title: "Method", render: (_, p) => METHOD[p.method] },
                  { title: "Applied", align: "right", render: (_, p) => peso(p.applied) },
                ]}
              />
            )}
          </div>

          {d.memos.length > 0 ? (
            <div>
              <h3 className="mb-2 text-sm font-semibold">Memos</h3>
              <Table
                rowKey="memoNo"
                size="small"
                pagination={false}
                dataSource={d.memos}
                columns={[
                  { title: "No.", dataIndex: "memoNo" },
                  { title: "Kind", render: (_, m) => <Tag color={m.kind === "Credit" ? "green" : "orange"}>{m.kind === "Credit" ? "Credit" : "Debit"}</Tag> },
                  { title: "Date", render: (_, m) => day(m.date) },
                  { title: "Reason", dataIndex: "reason" },
                  { title: "Amount", align: "right", render: (_, m) => peso(m.amount) },
                ]}
              />
            </div>
          ) : null}
        </div>
      ) : null}
    </Drawer>
  );
}

/**
 * The bills waiting for the signed-in user's signature. Approving puts their name, date and time on the bill in place of the blank line;
 * not approving opens a dispute with the reason the agency sees. Names before theirs on the bill sign first.
 */
function ApprovalsTab({ rows, canDownload, onView }: { rows: PortalBillSignoff[]; canDownload: boolean; onView: (invoiceId: string) => void }) {
  const { message } = App.useApp();
  const decide = useDecideSignoff();
  const [approving, setApproving] = useState<PortalBillSignoff | null>(null);
  const [rejecting, setRejecting] = useState<PortalBillSignoff | null>(null);
  const [reason, setReason] = useState("");
  const [amount, setAmount] = useState<number | null>(null);

  const fail = (e: unknown) => message.error(e instanceof Error ? e.message : "The request failed.");

  async function approve(row: PortalBillSignoff) {
    await decide.mutateAsync({ id: row.id, approve: true });
    message.success("Bill approved.");
  }

  async function submitReject() {
    if (!rejecting) return;
    try {
      await decide.mutateAsync({ id: rejecting.id, approve: false, reason, amount });
      message.success("Your dispute was sent to the agency. Its reply shows under the bill.");
      setRejecting(null);
      setReason("");
      setAmount(null);
    } catch (e) {
      fail(e);
    }
  }

  return (
    <>
      <FitTable<PortalBillSignoff>
        rowKey="id"
        size="small"
        dataSource={rows}
        pagination={{ pageSize: 25, hideOnSinglePage: true }}
        locale={{ emptyText: <Empty description="Nothing is waiting for your approval." /> }}
        columns={[
          { title: "SI/BS no.", render: (_, r) => r.siNo ?? "—" },
          { title: "Period", render: (_, r) => period(r.periodFrom, r.periodTo) },
          { title: "Amount due", align: "right", render: (_, r) => peso(r.amount) },
          {
            title: "You sign as",
            render: (_, r) => (
              <div>
                <div>{r.label}</div>
                <div className="text-xs text-gray-500">{r.name}</div>
              </div>
            ),
          },
          {
            title: "Status",
            render: (_, r) => (r.canDecide ? <Tag color="blue">Ready for you</Tag> : <Tag>Waiting for the names before yours</Tag>),
          },
          {
            title: "Actions",
            align: "right",
            fixed: "right",
            render: (_, r) => (
              <div className="flex justify-end gap-1">
                <RowAction title="View" icon={<EyeOutlined />} onClick={() => onView(r.invoiceId)} />
                {canDownload ? (
                  <RowAction title="PDF" icon={<FilePdfOutlined />} href={fileUrl(`billing/bills/${r.invoiceId}/bill.pdf`)} target="_blank" rel="noopener" />
                ) : null}
                <Button type="primary" size="small" icon={<CheckOutlined />} disabled={!r.canDecide} onClick={() => setApproving(r)}>
                  Approve
                </Button>
                <Button size="small" danger icon={<CloseOutlined />} disabled={!r.canDecide} onClick={() => setRejecting(r)}>
                  Dispute
                </Button>
              </div>
            ),
          },
        ]}
      />
      {approving ? (
        <SignatureDialog
          title={`Approve bill ${approving.siNo ?? ""}?`}
          intro={`Your signature will print on this bill above "${approving.name}" (${approving.label}), with the date and time.`}
          okText="Approve"
          withoutText={approving.signatureRequired ? undefined : "Approve without a signature"}
          onConfirm={() => approve(approving)}
          onClose={() => setApproving(null)}
        />
      ) : null}
      <Modal
        open={!!rejecting}
        title={`Dispute bill ${rejecting?.siNo ?? ""}`}
        okText="Send to the agency"
        okButtonProps={{ danger: true, disabled: reason.trim() === "", loading: decide.isPending }}
        onOk={() => void submitReject()}
        onCancel={() => {
          setRejecting(null);
          setReason("");
          setAmount(null);
        }}
        destroyOnHidden
      >
        <p className="mt-0 text-sm text-gray-600">
          Tell the agency what is wrong. Your approval waits while it answers: it can reply here, credit the bill, correct and re-issue it, or explain why it stands. Then you approve it or
          dispute it again.
        </p>
        <Input.TextArea rows={4} maxLength={500} showCount value={reason} onChange={(e) => setReason(e.target.value)} placeholder="What is wrong with this bill?" />
        <div className="mt-3 flex flex-col gap-1">
          <span className="text-sm text-gray-600">Amount in question (optional)</span>
          <InputNumber className="w-full" min={0} precision={2} value={amount} onChange={(v) => setAmount(v)} />
        </div>
      </Modal>
    </>
  );
}

/** The disputes on a bill with the agency's replies; an open one can be answered or taken back. */
function DisputeSection({ disputes }: { disputes: PortalDispute[] }) {
  const { message, modal } = App.useApp();
  const reply = useReplyDispute();
  const withdraw = useWithdrawDispute();
  const [texts, setTexts] = useState<Record<string, string>>({});
  if (disputes.length === 0) return null;

  const fail = (e: unknown) => message.error(e instanceof Error ? e.message : "The request failed.");

  async function send(id: string) {
    try {
      await reply.mutateAsync({ id, text: texts[id] ?? "" });
      setTexts((t) => ({ ...t, [id]: "" }));
    } catch (e) {
      fail(e);
    }
  }

  function confirmWithdraw(id: string) {
    modal.confirm({
      title: "Take back this dispute?",
      content: "Your approval of the bill opens again, for you to approve it or dispute it anew.",
      okText: "Take back",
      onOk: async () => {
        try {
          await withdraw.mutateAsync(id);
        } catch (e) {
          fail(e);
        }
      },
    });
  }

  return (
    <div>
      <h3 className="mb-2 text-sm font-semibold">Disputes</h3>
      <div className="flex flex-col gap-3">
        {disputes.map((x) => (
          <div key={x.id} className="rounded-lg border border-gray-200 p-3">
            <div className="flex flex-wrap items-center gap-2 text-sm">
              <Tag color={DISPUTE_STATE[x.state].color}>{DISPUTE_STATE[x.state].label}</Tag>
              <span>Raised {day(x.raisedOn)}</span>
              {x.amount !== null ? <span className="text-gray-500">· {peso(x.amount)} in question</span> : null}
            </div>
            <div className="mt-2 flex flex-col gap-2">
              {x.messages.map((m) => (
                <div key={m.id} className={`rounded-md p-2 text-sm ${m.fromClient ? "bg-orange-50" : "bg-blue-50"}`}>
                  <div className="text-xs text-gray-500">
                    {m.fromClient ? "You" : "Agency"} · {m.author} · {dayjs(m.at).format("MMM D, YYYY h:mm A")}
                  </div>
                  <div className="whitespace-pre-wrap">{m.text}</div>
                </div>
              ))}
            </div>
            {x.state !== "Open" && x.resolution ? <p className="mb-0 mt-2 text-sm text-gray-600">Outcome: {x.resolution}</p> : null}
            {x.canReply ? (
              <div className="mt-3 flex flex-col gap-2">
                <Input.TextArea
                  rows={2}
                  maxLength={2000}
                  value={texts[x.id] ?? ""}
                  onChange={(e) => setTexts((t) => ({ ...t, [x.id]: e.target.value }))}
                  placeholder="Write a reply to the agency"
                />
                <div className="flex justify-end gap-2">
                  <Button onClick={() => confirmWithdraw(x.id)}>Take back dispute</Button>
                  <Button type="primary" loading={reply.isPending} disabled={(texts[x.id] ?? "").trim() === ""} onClick={() => void send(x.id)}>
                    Reply
                  </Button>
                </div>
              </div>
            ) : null}
          </div>
        ))}
      </div>
    </div>
  );
}

/** The signatures a bill asks for and where each stands. Nothing is shown for a bill with no digital signatures. */
function SignoffList({ id }: { id: string }) {
  const signoffs = useBillSignoffs(id);
  const rows = signoffs.data ?? [];
  if (rows.length === 0) return null;
  return (
    <div>
      <h3 className="mb-2 text-sm font-semibold">
        <EditOutlined className="mr-1" />
        Approvals
      </h3>
      <Table
        rowKey="id"
        size="small"
        pagination={false}
        dataSource={rows}
        columns={[
          { title: "Role", dataIndex: "label" },
          {
            title: "Name",
            render: (_, r) => (
              <div>
                <div>{r.name}</div>
                {r.title ? <div className="text-xs text-gray-500">{r.title}</div> : null}
              </div>
            ),
          },
          {
            title: "Status",
            render: (_, r) => (
              <div>
                <Tag color={SIGNOFF[r.status].color}>{SIGNOFF[r.status].label}</Tag>
                {r.decidedAt ? <div className="text-xs text-gray-500">{dayjs(r.decidedAt).format("MMM D, YYYY h:mm A")}</div> : null}
                {r.reason ? <div className="text-xs text-gray-500">{r.reason}</div> : null}
                {r.signature ? (
                  <div className="mt-1 w-40">
                    <SignatureImage image={r.signature} name={r.name} />
                  </div>
                ) : null}
              </div>
            ),
          },
        ]}
      />
    </div>
  );
}

/** The payments the agency recorded, with the bills each settled. Selecting one opens what was recorded and the files shared with the client. */
function PaymentsTab() {
  const payments = usePortalPayments(true);
  const [openId, setOpenId] = useState<string | null>(null);
  if (payments.isError)
    return <Alert type="error" showIcon title={payments.error instanceof Error ? payments.error.message : "The payments could not be loaded."} />;
  return (
    <>
      <PaymentProofs />
      <FitTable<PortalPayment>
        rowKey="id"
        size="small"
        loading={payments.isLoading}
        dataSource={payments.data ?? []}
        pagination={{ pageSize: 25, hideOnSinglePage: true }}
        locale={{ emptyText: <Empty description="No payments recorded yet." /> }}
        rowClassName="cursor-pointer"
        onRow={(p) => ({ onClick: () => setOpenId(p.id) })}
        columns={[
          { title: "Date", render: (_, p) => day(p.date) },
          { title: "Receipt no.", render: (_, p) => p.receiptNo ?? "—" },
          { title: "Method", render: (_, p) => [METHOD[p.method], p.referenceNo].filter(Boolean).join(" ") },
          { title: "Amount", align: "right", render: (_, p) => peso(p.amount) },
          { title: "Settled bills", render: (_, p) => (p.bills.length > 0 ? p.bills.join(", ") : "—") },
        ]}
      />
      <PaymentDrawer id={openId} onClose={() => setOpenId(null)} />
    </>
  );
}

/** One payment as the agency recorded it: how it was paid, the receipt, the tax withheld, the bills it settled and the files shared with the client. */
function PaymentDrawer({ id, onClose }: { id: string | null; onClose: () => void }) {
  const { message, modal } = App.useApp();
  const payment = usePortalPayment(id);
  const uploadCertificate = useUploadCertificate();
  const removeCertificate = useRemoveCertificate();
  const input = useRef<HTMLInputElement>(null);
  const d = payment.data;
  const fail = (e: unknown) => message.error(e instanceof Error ? e.message : "The request failed.");

  function pick(files: FileList | null) {
    const file = files?.[0];
    if (!file || !d) return;
    uploadCertificate.mutate({ id: d.id, file }, { onSuccess: () => message.success("Your 2307 was sent to the agency."), onError: fail });
  }

  function confirmRemove(fileId: string, name: string) {
    if (!d) return;
    modal.confirm({
      title: "Remove this file?",
      content: name,
      okText: "Remove",
      okButtonProps: { danger: true },
      onOk: () => removeCertificate.mutateAsync({ id: d.id, fileId }).catch(fail),
    });
  }
  return (
    <Drawer open={!!id} onClose={onClose} size="large" title={d ? `Payment ${d.receiptNo ?? day(d.date)}` : "Payment"} destroyOnHidden>
      {payment.isError ? (
        <Alert type="error" showIcon title={payment.error instanceof Error ? payment.error.message : "The payment could not be loaded."} />
      ) : !d ? (
        <div className="flex justify-center p-8">
          <Spin />
        </div>
      ) : (
        <div className="flex flex-col gap-4">
          <Descriptions size="small" column={2} bordered>
            <Descriptions.Item label="Date">{day(d.date)}</Descriptions.Item>
            <Descriptions.Item label="Method">{METHOD[d.method]}</Descriptions.Item>
            <Descriptions.Item label="Reference no.">{d.referenceNo ?? "—"}</Descriptions.Item>
            <Descriptions.Item label="Bank">{d.bank ?? "—"}</Descriptions.Item>
            <Descriptions.Item label="Official receipt no.">{d.receiptNo ?? "—"}</Descriptions.Item>
            <Descriptions.Item label="Amount received">{peso(d.amount)}</Descriptions.Item>
            {d.withholding > 0 ? (
              <>
                <Descriptions.Item label="Tax withheld">{peso(d.withholding)}</Descriptions.Item>
                <Descriptions.Item label="BIR 2307 certificate">
                  {d.certificateReceivedOn ? `Received ${day(d.certificateReceivedOn)}` : "Not received yet"}
                </Descriptions.Item>
              </>
            ) : null}
          </Descriptions>

          <div>
            <div className="mb-2 font-medium">Settled bills</div>
            <Table
              rowKey="siNo"
              size="small"
              pagination={false}
              dataSource={d.bills}
              locale={{ emptyText: "Not applied to a bill: it stays on your account." }}
              columns={[
                { title: "SI/BS no.", dataIndex: "siNo" },
                { title: "Applied", align: "right", render: (_, b) => peso(b.amount) },
              ]}
            />
          </div>

          <div>
            <div className="mb-2 flex items-center justify-between gap-2">
              <span className="font-medium">Files</span>
              {d.canUploadCertificate ? (
                <>
                  <Button size="small" icon={<UploadOutlined />} loading={uploadCertificate.isPending} onClick={() => input.current?.click()}>
                    Upload your 2307
                  </Button>
                  <input
                    ref={input}
                    type="file"
                    hidden
                    accept="application/pdf,image/png,image/jpeg,image/webp"
                    onChange={(e) => {
                      pick(e.target.files);
                      e.target.value = "";
                    }}
                  />
                </>
              ) : null}
            </div>
            {d.canUploadCertificate ? (
              <p className="mb-2 mt-0 text-xs text-gray-500">
                {peso(d.withholding)} was withheld on this payment. Upload the BIR 2307 certificate (PDF or picture, up to 5 MB); the agency checks it and marks it received.
              </p>
            ) : null}
            {d.files.length === 0 ? (
              <span className="text-sm text-gray-500">No files yet.</span>
            ) : (
              <ul className="m-0 flex list-none flex-col gap-1 p-0">
                {d.files.map((file) => (
                  <li key={file.id} className="flex items-center gap-2 rounded border border-gray-200 px-2 py-1">
                    <FilePdfOutlined />
                    <a className="min-w-0 flex-1 truncate" href={fileUrl(`billing/payments/${d.id}/files/${file.id}`, { view: "1" })} target="_blank" rel="noopener noreferrer">
                      {file.fileName}
                    </a>
                    {file.byClient ? <Tag className="m-0">Uploaded by you</Tag> : null}
                    {file.canRemove ? <Button size="small" type="text" danger icon={<DeleteOutlined />} aria-label={`Remove ${file.fileName}`} onClick={() => confirmRemove(file.id, file.fileName)} /> : null}
                    <Button size="small" type="text" icon={<DownloadOutlined />} aria-label={`Download ${file.fileName}`} href={fileUrl(`billing/payments/${d.id}/files/${file.id}`)} />
                  </li>
                ))}
              </ul>
            )}
          </div>
        </div>
      )}
    </Drawer>
  );
}

/** The statement of account for a period: brought forward, the period's bills, payments and memos, and the balance due. */
function StatementTab({ canDownload }: { canDownload: boolean }) {
  const [range, setRange] = useState<[Dayjs, Dayjs]>([dayjs().subtract(2, "month").startOf("month"), dayjs()]);
  const query = { from: range[0].format(DATE), to: range[1].format(DATE) };
  const statement = useStatement(query);
  const st: StatementView | undefined = statement.data;

  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <MobileRangePicker
          value={range}
          allowClear={false}
          onChange={(value) => {
            if (value?.[0] && value[1]) setRange([value[0], value[1]]);
          }}
        />
        {canDownload ? (
          <>
            <Button icon={<FilePdfOutlined />} href={fileUrl("billing/statement.pdf", query)} target="_blank" rel="noopener">
              PDF
            </Button>
            <Button icon={<FileExcelOutlined />} href={fileUrl("billing/statement.xlsx", query)}>
              Excel
            </Button>
          </>
        ) : null}
      </div>
      {statement.isError ? <Alert type="error" showIcon title={statement.error instanceof Error ? statement.error.message : "The statement could not be loaded."} /> : null}
      <Table
        rowKey={(l) => `${l.entry.date}-${l.entry.kind}-${l.entry.reference}`}
        size="small"
        loading={statement.isLoading}
        dataSource={st?.lines ?? []}
        pagination={false}
        scroll={{ x: "max-content" }}
        locale={{ emptyText: <Empty description="Nothing billed or paid in this period." /> }}
        title={() => (st ? <span className="text-sm">Balance brought forward: <strong>{peso(st.opening)}</strong></span> : null)}
        footer={() =>
          st ? (
            <span className="text-sm">
              Balance due on {day(st.to)}: <strong>{peso(st.closing)}</strong>
            </span>
          ) : null
        }
        columns={[
          { title: "Date", render: (_, l) => day(l.entry.date) },
          { title: "Reference", render: (_, l) => l.entry.reference },
          { title: "Particulars", render: (_, l) => l.entry.description },
          { title: "Charges", align: "right", render: (_, l) => (l.entry.charge ? peso(l.entry.charge) : "") },
          { title: "Payments / credits", align: "right", render: (_, l) => (l.entry.credit ? peso(l.entry.credit) : "") },
          { title: "Balance", align: "right", render: (_, l) => peso(l.balance) },
        ]}
      />
    </div>
  );
}
