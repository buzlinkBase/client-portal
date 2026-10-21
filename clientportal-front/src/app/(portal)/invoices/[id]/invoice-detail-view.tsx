"use client";

import { DownloadOutlined, FilePdfOutlined, PaperClipOutlined, PrinterOutlined } from "@ant-design/icons";
import { Alert, App, Button, Descriptions, Form, Input, InputNumber, Modal, Select, Spin, Table, Tag } from "antd";
import dayjs from "dayjs";
import Link from "next/link";
import { useState } from "react";
import { INVOICE_STATUS, peso } from "@/lib/format";
import { useCreateDispute, useInvoice, useInvoiceAttachments, useInvoiceTimeLogs } from "@/lib/queries";
import type { InvoiceLine, PaymentSummary } from "@/lib/types";

interface DisputeForm {
  invoiceLineId?: string;
  dtrRecordId?: string;
  amount: number;
  reason: string;
}

export function InvoiceDetailView({ id, canDownload, canPay, canDispute }: { id: string; canDownload: boolean; canPay: boolean; canDispute: boolean }) {
  const { message } = App.useApp();
  const invoice = useInvoice(id);
  const attachments = useInvoiceAttachments(id, canDownload && (invoice.data?.attachments ?? 0) > 0);
  const createDispute = useCreateDispute();
  const [disputeOpen, setDisputeOpen] = useState(false);
  const [disputeForm] = Form.useForm<DisputeForm>();
  // Invoices from a billing run keep the time logs they were billed from: a dispute can name one guard on one day.
  const timeLogs = useInvoiceTimeLogs(id, disputeOpen && canDownload && !!invoice.data?.arrangementId);

  if (invoice.isLoading) return <Spin />;
  if (invoice.isError || !invoice.data) return <Alert type="error" showIcon title="This invoice could not be found." />;

  const { summary, lines, payments, subtotal, vatAmount, dtrSummaryRecords, memos, arrangementId, referenceNo } = invoice.data;
  const canRaiseDispute = canDispute && summary.displayStatus !== "Voided" && summary.displayStatus !== "Approved";

  async function submitDispute(values: DisputeForm) {
    try {
      await createDispute.mutateAsync({
        invoiceId: id,
        invoiceLineId: values.invoiceLineId ?? null,
        amount: values.amount,
        reason: values.reason,
        dtrRecordId: values.dtrRecordId ?? null,
      });
      message.success("Your dispute was sent. We will reply in the Disputes page.");
      setDisputeOpen(false);
      disputeForm.resetFields();
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  }
  const status = INVOICE_STATUS[summary.displayStatus] ?? { color: "default", label: summary.displayStatus };
  const download = (suffix: string) => `/api/download/invoices/${id}/${suffix}`;

  return (
    <div className="flex flex-col gap-4">
      <div className="rounded-xl bg-white p-4 sm:p-6">
        <div className="mb-4 flex flex-wrap items-center gap-2">
          <h1 className="m-0 mr-auto text-xl font-semibold">Invoice {summary.number}</h1>
          <Tag color={status.color}>{status.label}</Tag>
          {canDownload ? (
            <>
              {arrangementId ? (
                <Button icon={<FilePdfOutlined />} href={download("packet.pdf")} target="_blank">
                  Billing statement (PDF)
                </Button>
              ) : (
                <Button icon={<PrinterOutlined />} href={download("print")} target="_blank">
                  View / print
                </Button>
              )}
              {summary.hasFile ? (
                <Button icon={<DownloadOutlined />} href={download("file")}>
                  Original file
                </Button>
              ) : null}
              {dtrSummaryRecords > 0 ? (
                <Button icon={<DownloadOutlined />} href={download("dtr-summary.csv")}>
                  Time-log summary
                </Button>
              ) : null}
            </>
          ) : null}
        </div>

        <Descriptions size="small" column={{ xs: 1, sm: 2, md: 3 }} bordered>
          {referenceNo ? <Descriptions.Item label="Reference no.">{referenceNo}</Descriptions.Item> : null}
          <Descriptions.Item label="Period">{`${summary.periodFrom} → ${summary.periodTo}`}</Descriptions.Item>
          <Descriptions.Item label="Invoice date">{summary.invoiceDate}</Descriptions.Item>
          <Descriptions.Item label="Due date">{summary.dueDate}</Descriptions.Item>
          <Descriptions.Item label="Total">{peso(summary.total)}</Descriptions.Item>
          {summary.memoTotal !== 0 ? (
            <Descriptions.Item label="Credit / debit memos">{peso(summary.memoTotal)}</Descriptions.Item>
          ) : null}
          <Descriptions.Item label="Paid">{peso(summary.amountPaid)}</Descriptions.Item>
          <Descriptions.Item label="Balance">
            <b>{peso(summary.balance)}</b>
          </Descriptions.Item>
        </Descriptions>

        {summary.displayStatus === "Overdue" ? (
          <Alert className="mt-4" type="error" showIcon title={`This invoice is ${summary.daysOverdue} day(s) past its due date.`} />
        ) : null}
        {canRaiseDispute ? (
          <Button className="mt-4" onClick={() => setDisputeOpen(true)}>
            Dispute this invoice
          </Button>
        ) : null}
        {canPay && summary.balance > 0 && summary.displayStatus !== "Voided" ? (
          <p className="mt-4 mb-0 text-sm">
            Paid already? <Link href={`/payments?invoice=${id}`}>Upload your proof of payment</Link> so we can confirm it.
          </p>
        ) : null}
      </div>

      <div className="rounded-xl bg-white p-4 sm:p-6">
        <h2 className="mt-0 mb-3 text-base font-semibold">What you are billed for</h2>
        <Table<InvoiceLine>
          rowKey="id"
          size="small"
          pagination={false}
          dataSource={lines}
          scroll={{ x: "max-content" }}
          columns={[
            {
              title: "Description",
              render: (_, l) => (
                <div>
                  <div>{l.description}</div>
                  {l.reason ? <div className="text-xs text-gray-500">{l.reason}</div> : null}
                </div>
              ),
            },
            { title: "Hours / qty", align: "right", render: (_, l) => l.quantity.toFixed(2) },
            { title: "Rate", align: "right", render: (_, l) => l.unitRate.toFixed(2) },
            { title: "Amount", align: "right", render: (_, l) => peso(l.amount) },
          ]}
          summary={() => (
            <>
              <Table.Summary.Row>
                <Table.Summary.Cell index={0} colSpan={3} align="right">
                  Subtotal
                </Table.Summary.Cell>
                <Table.Summary.Cell index={1} align="right">
                  {peso(subtotal)}
                </Table.Summary.Cell>
              </Table.Summary.Row>
              <Table.Summary.Row>
                <Table.Summary.Cell index={0} colSpan={3} align="right">
                  VAT
                </Table.Summary.Cell>
                <Table.Summary.Cell index={1} align="right">
                  {peso(vatAmount)}
                </Table.Summary.Cell>
              </Table.Summary.Row>
              <Table.Summary.Row>
                <Table.Summary.Cell index={0} colSpan={3} align="right">
                  <b>Total</b>
                </Table.Summary.Cell>
                <Table.Summary.Cell index={1} align="right">
                  <b>{peso(summary.total)}</b>
                </Table.Summary.Cell>
              </Table.Summary.Row>
            </>
          )}
        />
      </div>

      {(attachments.data ?? []).length > 0 ? (
        <div className="rounded-xl bg-white p-4 sm:p-6">
          <h2 className="mt-0 mb-3 text-base font-semibold">Supporting documents</h2>
          <ul className="m-0 flex list-none flex-col gap-2 p-0">
            {(attachments.data ?? []).map((a) => (
              <li key={a.id}>
                <a href={`/api/download/invoices/attachments/${a.id}/file`} target="_blank" rel="noreferrer">
                  <PaperClipOutlined /> {a.title}
                </a>
                <span className="ml-2 text-xs text-gray-500">{a.fileName}</span>
              </li>
            ))}
          </ul>
        </div>
      ) : null}

      {memos.length > 0 ? (
        <div className="rounded-xl bg-white p-4 sm:p-6">
          <h2 className="mt-0 mb-3 text-base font-semibold">Credit and debit memos</h2>
          <Table scroll={{ x: "max-content" }}
            rowKey="id"
            size="small"
            pagination={false}
            dataSource={memos}
            columns={[
              { title: "Memo", dataIndex: "number" },
              { title: "Type", render: (_, m) => (m.kind === "Credit" ? <Tag color="green">Credit</Tag> : <Tag color="orange">Debit</Tag>) },
              { title: "Date", dataIndex: "memoDate" },
              { title: "Reason", dataIndex: "reason" },
              { title: "Amount", align: "right", render: (_, m) => peso(m.total) },
            ]}
          />
        </div>
      ) : null}

      <Modal
        title="Dispute this invoice"
        open={disputeOpen}
        okText="Send dispute"
        confirmLoading={createDispute.isPending}
        onCancel={() => setDisputeOpen(false)}
        onOk={() => disputeForm.submit()}
        destroyOnHidden
      >
        <Form form={disputeForm} layout="vertical" requiredMark={false} onFinish={submitDispute}>
          <Form.Item label="Which line?" name="invoiceLineId" extra="Optional. Leave empty if it is about the invoice as a whole.">
            <Select allowClear placeholder="Whole invoice" options={lines.map((l) => ({ value: l.id, label: `${l.description} (${peso(l.amount)})` }))} />
          </Form.Item>
          {arrangementId && canDownload ? (
            <Form.Item label="Which time log?" name="dtrRecordId" extra="Optional. Pick the guard and day if it is about attendance.">
              <Select
                allowClear
                showSearch
                optionFilterProp="label"
                placeholder="No specific time log"
                loading={timeLogs.isLoading}
                options={(timeLogs.data ?? []).map((t) => ({
                  value: t.recordId,
                  label: `${dayjs(t.date).format("MMM D")} · ${t.guard} · ${t.shift} · ${(t.regular + t.overtime).toFixed(2)} hrs`,
                }))}
              />
            </Form.Item>
          ) : null}
          <Form.Item
            label="Amount you are disputing"
            name="amount"
            rules={[{ required: true, type: "number", min: 0.01, max: summary.total, message: "Enter an amount up to the invoice total." }]}
          >
            <InputNumber className="w-full" min={0} precision={2} />
          </Form.Item>
          <Form.Item label="What is wrong?" name="reason" rules={[{ required: true, min: 5, message: "Explain what is wrong." }]}>
            <Input.TextArea rows={4} maxLength={2000} />
          </Form.Item>
        </Form>
        <p className="mb-0 text-xs text-gray-500">The disputed amount is not chased with payment reminders while we review it.</p>
      </Modal>

      {payments.length > 0 ? (
        <div className="rounded-xl bg-white p-4 sm:p-6">
          <h2 className="mt-0 mb-3 text-base font-semibold">Payments received</h2>
          <Table<PaymentSummary> scroll={{ x: "max-content" }}
            rowKey="id"
            size="small"
            pagination={false}
            dataSource={payments}
            columns={[
              { title: "Date", dataIndex: "paymentDate" },
              { title: "Reference", dataIndex: "reference" },
              { title: "Receipt", render: (_, p) => p.receiptNumber ?? "—" },
              { title: "Applied", align: "right", render: (_, p) => peso(p.allocated) },
            ]}
          />
        </div>
      ) : null}
    </div>
  );
}
