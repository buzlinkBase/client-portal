"use client";

import { UploadOutlined } from "@ant-design/icons";
import { App, Button, DatePicker, Form, Input, InputNumber, Modal, Select, Table, Tag, Upload, type UploadFile } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import { useState } from "react";
import { peso } from "@/lib/format";
import { useInvoices, useMyPayments, useSubmitProof } from "@/lib/queries";
import type { PaymentSummary } from "@/lib/types";

const STATUS = {
  Pending: { color: "gold", label: "Waiting for review" },
  Confirmed: { color: "green", label: "Confirmed" },
  Rejected: { color: "red", label: "Rejected" },
} as const;

const METHODS = [
  { value: "BankTransfer", label: "Bank transfer" },
  { value: "Check", label: "Check" },
  { value: "Cash", label: "Cash" },
  { value: "Online", label: "Online payment" },
];

interface ProofForm {
  paymentDate: Dayjs;
  amount: number;
  method: string;
  reference: string;
  invoiceId?: string;
  notes?: string;
  file: UploadFile[];
}

export function PaymentsView({ canSubmit, invoiceId }: { canSubmit: boolean; invoiceId?: string }) {
  const { message } = App.useApp();
  const payments = useMyPayments();
  const invoices = useInvoices(1);
  const submit = useSubmitProof();
  const [open, setOpen] = useState(!!invoiceId && canSubmit);
  const [form] = Form.useForm<ProofForm>();

  const payable = (invoices.data?.rows ?? []).filter((i) => i.balance > 0 && i.displayStatus !== "Voided");

  async function onFinish(values: ProofForm) {
    const file = values.file?.[0]?.originFileObj;
    if (!file) return;
    const body = new FormData();
    body.set("paymentDate", values.paymentDate.format("YYYY-MM-DD"));
    body.set("amount", String(values.amount));
    body.set("method", values.method);
    body.set("reference", values.reference ?? "");
    if (values.invoiceId) body.set("invoiceId", values.invoiceId);
    if (values.notes) body.set("notes", values.notes);
    body.set("file", file);
    try {
      await submit.mutateAsync(body);
      message.success("Thank you. Your proof of payment was sent for review.");
      setOpen(false);
      form.resetFields();
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The upload failed.");
    }
  }

  return (
    <div className="rounded-xl bg-white p-4 sm:p-6">
      <div className="mb-4 flex flex-wrap items-center justify-between gap-2">
        <h1 className="m-0 text-xl font-semibold">Payments</h1>
        {canSubmit ? (
          <Button type="primary" icon={<UploadOutlined />} onClick={() => setOpen(true)}>
            Upload proof of payment
          </Button>
        ) : null}
      </div>

      <Table<PaymentSummary>
        rowKey="id"
        size="small"
        loading={payments.isLoading}
        dataSource={payments.data ?? []}
        scroll={{ x: "max-content" }}
        pagination={{ pageSize: 20, hideOnSinglePage: true }}
        columns={[
          { title: "Date", dataIndex: "paymentDate" },
          { title: "Reference", dataIndex: "reference" },
          { title: "Amount", align: "right", render: (_, p) => peso(p.amount) },
          { title: "Receipt no.", render: (_, p) => p.receiptNumber ?? "—" },
          {
            title: "Status",
            render: (_, p) => (
              <div>
                <Tag color={STATUS[p.status].color}>{STATUS[p.status].label}</Tag>
                {p.status === "Rejected" && p.rejectReason ? <div className="text-xs text-red-600">{p.rejectReason}</div> : null}
              </div>
            ),
          },
        ]}
      />

      <Modal
        title="Upload proof of payment"
        open={open}
        onCancel={() => setOpen(false)}
        onOk={() => form.submit()}
        okText="Send"
        confirmLoading={submit.isPending}
        destroyOnHidden
      >
        <Form
          form={form}
          layout="vertical"
          onFinish={onFinish}
          requiredMark={false}
          initialValues={{ paymentDate: dayjs(), method: "BankTransfer", invoiceId }}
        >
          <Form.Item label="Invoice" name="invoiceId" extra="Choose the invoice you paid, if it was for one invoice.">
            <Select
              allowClear
              placeholder="Not sure / several invoices"
              options={payable.map((i) => ({ value: i.id, label: `${i.number} · balance ${peso(i.balance)}` }))}
            />
          </Form.Item>
          <Form.Item label="Amount paid" name="amount" rules={[{ required: true, type: "number", min: 0.01, message: "Enter the amount." }]}>
            <InputNumber className="w-full" min={0} precision={2} />
          </Form.Item>
          <Form.Item label="Payment date" name="paymentDate" rules={[{ required: true, message: "Choose the date." }]}>
            <DatePicker className="w-full" disabledDate={(d) => d.isAfter(dayjs(), "day")} />
          </Form.Item>
          <Form.Item label="How did you pay?" name="method">
            <Select options={METHODS} />
          </Form.Item>
          <Form.Item label="Reference number" name="reference" rules={[{ required: true, message: "Enter the bank reference, check number or slip number." }]}>
            <Input maxLength={100} />
          </Form.Item>
          <Form.Item
            label="Deposit slip, transfer screenshot or check photo"
            name="file"
            valuePropName="fileList"
            getValueFromEvent={(e: { fileList: UploadFile[] }) => e.fileList.slice(-1)}
            rules={[{ required: true, message: "Attach your proof." }]}
            extra="PDF, PNG or JPEG, up to 10 MB."
          >
            <Upload accept=".pdf,.png,.jpg,.jpeg" beforeUpload={() => false} maxCount={1}>
              <Button icon={<UploadOutlined />}>Choose file</Button>
            </Upload>
          </Form.Item>
          <Form.Item label="Notes (optional)" name="notes">
            <Input.TextArea rows={2} maxLength={1000} />
          </Form.Item>
        </Form>
      </Modal>
    </div>
  );
}
