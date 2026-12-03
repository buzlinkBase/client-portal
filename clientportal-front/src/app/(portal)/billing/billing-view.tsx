"use client";

import { EyeOutlined, FileExcelOutlined, FilePdfOutlined, ReloadOutlined, SearchOutlined, WarningOutlined } from "@ant-design/icons";
import { Alert, Button, Drawer, Empty, Input, Segmented, Spin, Table, Tabs, Tag } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import { useMemo, useState } from "react";
import { MobileRangePicker } from "@/components/mobile-range-picker";
import { peso } from "@/lib/format";
import { P, can } from "@/lib/permissions";
import { useBill, useBillingSummary, useBills, usePortalPayments, useStatement } from "@/lib/queries";
import type { BillSettlement, PaymentMethod, PortalBill, PortalPayment, SessionUser, StatementView } from "@/lib/types";
import { useUrlFilters } from "@/lib/use-url-filters";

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
  Other: "Other",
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
          <Table<PortalBill>
            rowKey="id"
            size="small"
            loading={bills.isLoading}
            dataSource={rows}
            scroll={{ x: "max-content" }}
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
                title: "",
                align: "right",
                fixed: "right",
                render: (_, b) => (
                  <div className="flex justify-end gap-1">
                    <Button size="small" icon={<EyeOutlined />} onClick={() => setOpenId(b.id)}>
                      View
                    </Button>
                    {canDownload ? (
                      <>
                        <Button size="small" icon={<FilePdfOutlined />} href={fileUrl(`billing/bills/${b.id}/bill.pdf`)} target="_blank" rel="noopener">
                          PDF
                        </Button>
                        <Button size="small" icon={<FileExcelOutlined />} href={fileUrl(`billing/bills/${b.id}/bill.xlsx`)}>
                          Excel
                        </Button>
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
    ...(canSeePayments ? [{ key: "payments", label: "Payments", children: <PaymentsTab /> }] : []),
    { key: "statement", label: "Statement of account", children: <StatementTab canDownload={canDownload} /> },
  ];

  return (
    <div className="flex flex-col gap-4">
      {s && s.overdue > 0 ? (
        <Alert
          type="error"
          showIcon
          icon={<WarningOutlined />}
          title={`${peso(s.overdue)} is overdue on ${s.overdueBills} bill${s.overdueBills === 1 ? "" : "s"}.`}
          description="Please settle it, or contact the agency if a bill needs correcting."
        />
      ) : null}

      <div className="rounded-xl bg-white p-4 sm:p-6">
        <div className="mb-4 flex flex-wrap items-start gap-3">
          <div className="mr-auto">
            <h1 className="m-0 text-xl font-semibold">Billing</h1>
            <p className="m-0 text-sm text-gray-500">The bills the agency issued to you, what is left to pay, and your statement of account.</p>
          </div>
          <Button
            icon={<ReloadOutlined />}
            loading={summary.isFetching || bills.isFetching}
            onClick={() => {
              void summary.refetch();
              void bills.refetch();
            }}
          >
            Refresh
          </Button>
        </div>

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

        <Tabs activeKey={values.tab} onChange={(tab) => set({ tab })} items={tabs} />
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

/** The payments the agency recorded, with the bills each settled. */
function PaymentsTab() {
  const payments = usePortalPayments(true);
  return (
    <Table<PortalPayment>
      rowKey="id"
      size="small"
      loading={payments.isLoading}
      dataSource={payments.data ?? []}
      scroll={{ x: "max-content" }}
      pagination={{ pageSize: 25, hideOnSinglePage: true }}
      locale={{ emptyText: <Empty description="No payments recorded yet." /> }}
      columns={[
        { title: "Date", render: (_, p) => day(p.date) },
        { title: "Receipt no.", render: (_, p) => p.receiptNo ?? "—" },
        { title: "Method", render: (_, p) => [METHOD[p.method], p.referenceNo].filter(Boolean).join(" ") },
        { title: "Amount", align: "right", render: (_, p) => peso(p.amount) },
        { title: "Settled bills", render: (_, p) => (p.bills.length > 0 ? p.bills.join(", ") : "—") },
      ]}
    />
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
