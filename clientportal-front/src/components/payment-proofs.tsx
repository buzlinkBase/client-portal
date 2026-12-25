"use client";

import { PaperClipOutlined, SendOutlined, UploadOutlined } from "@ant-design/icons";
import { Alert, App, Button, DatePicker, Form, Input, InputNumber, Modal, Select, Table, Tag } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import { useRef, useState } from "react";
import { peso } from "@/lib/format";
import { useBills, usePaymentProofs, useSendPaymentProof } from "@/lib/queries";
import type { PaymentProof } from "@/lib/types";

const STATE: Record<PaymentProof["state"], { color: string; label: string }> = {
  Waiting: { color: "blue", label: "Being checked" },
  Accepted: { color: "green", label: "Recorded" },
  Rejected: { color: "red", label: "Not accepted" },
};

const day = (d: string) => dayjs(d).format("MMM D, YYYY");

interface ProofForm {
  invoiceId?: string;
  amount: number;
  paidOn: Dayjs;
  referenceNo?: string;
  notes?: string;
}

/** The payments the client told the agency about, and a form to send another. Hidden when the agency doesn't take them here. */
export function PaymentProofs() {
  const proofs = usePaymentProofs();
  const [sending, setSending] = useState(false);
  const data = proofs.data;
  if (!data || (!data.canSend && data.proofs.length === 0)) return null;

  return (
    <div className="mb-4 flex flex-col gap-2">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="font-medium">Payments you told us about</span>
        {data.canSend ? (
          <Button type="primary" icon={<SendOutlined />} onClick={() => setSending(true)}>
            Send proof of payment
          </Button>
        ) : null}
      </div>
      {data.proofs.length > 0 ? (
        <Table<PaymentProof>
          rowKey="id"
          size="small"
          dataSource={data.proofs}
          pagination={{ pageSize: 5, hideOnSinglePage: true }}
          scroll={{ x: "max-content" }}
          columns={[
            { title: "Paid on", render: (_, p) => day(p.paidOn) },
            { title: "Bill", render: (_, p) => p.siNo ?? "—" },
            { title: "Reference no.", render: (_, p) => p.referenceNo ?? "—" },
            { title: "Amount", align: "right", render: (_, p) => peso(p.amount) },
            {
              title: "File",
              render: (_, p) =>
                p.file ? (
                  <Button type="link" size="small" icon={<PaperClipOutlined />} href={`/api/download/billing/payment-proofs/${p.id}/files/${p.file.id}?view=1`} target="_blank">
                    {p.file.fileName}
                  </Button>
                ) : (
                  "—"
                ),
            },
            {
              title: "Status",
              render: (_, p) => (
                <div>
                  <Tag color={STATE[p.state].color}>{STATE[p.state].label}</Tag>
                  {p.decision ? <div className="text-xs">{p.state === "Accepted" ? `Receipt ${p.decision}` : p.decision}</div> : null}
                </div>
              ),
            },
          ]}
        />
      ) : null}
      <SendProofDialog open={sending} onClose={() => setSending(false)} />
    </div>
  );
}

function SendProofDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const { message } = App.useApp();
  const [form] = Form.useForm<ProofForm>();
  const [file, setFile] = useState<File | null>(null);
  const input = useRef<HTMLInputElement>(null);
  const bills = useBills();
  const send = useSendPaymentProof();
  const owed = (bills.data ?? []).filter((b) => b.balance > 0);

  function close() {
    form.resetFields();
    setFile(null);
    onClose();
  }

  function submit(v: ProofForm) {
    if (!v.referenceNo?.trim() && !file) {
      message.warning("Add the reference number or a file, so the agency can find the payment.");
      return;
    }
    send.mutate(
      { ...v, paidOn: v.paidOn.format("YYYY-MM-DD"), file },
      {
        onSuccess: () => {
          message.success("Sent. The agency will check it and record your payment.");
          close();
        },
        onError: (e) => message.error(e instanceof Error ? e.message : "The request failed."),
      },
    );
  }

  return (
    <Modal open={open} title="Send proof of payment" okText="Send" confirmLoading={send.isPending} onOk={() => form.submit()} onCancel={close} destroyOnHidden>
      <Form<ProofForm> form={form} layout="vertical" initialValues={{ paidOn: dayjs() }} onFinish={submit}>
        <Alert className="mb-4" type="info" showIcon title="This does not pay the bill. It tells the agency about a payment you already made." />
        <Form.Item name="invoiceId" label="Bill" extra="Leave empty when the payment covers several bills.">
          <Select
            allowClear
            showSearch={{ optionFilterProp: "label" }}
            options={owed.map((b) => ({ value: b.id, label: `${b.siNo ?? b.label} (${peso(b.balance)} to pay)` }))}
            onChange={(id: string | undefined) => {
              const bill = owed.find((b) => b.id === id);
              if (bill && !form.getFieldValue("amount")) form.setFieldValue("amount", bill.balance);
            }}
          />
        </Form.Item>
        <Form.Item name="amount" label="Amount paid" rules={[{ required: true, message: "Enter the amount you paid." }]}>
          <InputNumber className="w-full" min={0.01} precision={2} />
        </Form.Item>
        <Form.Item name="paidOn" label="Date paid" rules={[{ required: true, message: "Choose the date you paid." }]}>
          <DatePicker className="w-full" disabledDate={(d) => d.isAfter(dayjs(), "day")} />
        </Form.Item>
        <Form.Item name="referenceNo" label="Check or reference no.">
          <Input maxLength={60} />
        </Form.Item>
        <Form.Item name="notes" label="Notes">
          <Input.TextArea rows={2} maxLength={500} />
        </Form.Item>
        <Form.Item label="Deposit slip or transfer receipt" extra="PDF, JPG or PNG, up to 5 MB.">
          <Button icon={<UploadOutlined />} onClick={() => input.current?.click()}>
            {file ? file.name : "Choose a file"}
          </Button>
          <input
            ref={input}
            type="file"
            hidden
            accept=".pdf,.png,.jpg,.jpeg"
            onChange={(e) => {
              setFile(e.target.files?.[0] ?? null);
              e.target.value = "";
            }}
          />
        </Form.Item>
      </Form>
    </Modal>
  );
}
