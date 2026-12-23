"use client";

import { DownloadOutlined, PlusOutlined, SearchOutlined } from "@ant-design/icons";
import { App, Button, Empty, Form, Input, InputNumber, Modal, Radio, Select, Tag, TimePicker } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import { useMemo, useState } from "react";
import { PageHeader } from "@/components/page-header";
import { useCancelManpower, useCreateManpower, useManpower, useSites } from "@/lib/queries";
import type { ManpowerRequest, ManpowerStatus } from "@/lib/types";
import { useUrlFilters } from "@/lib/use-url-filters";
import { MobileRangePicker } from "@/components/mobile-range-picker";
import { FitTable } from "@/components/fit-table";

const FILTER_DEFAULTS = { q: "", status: "all", site: "all" };

const STATUS: Record<ManpowerStatus, { color: string; label: string }> = {
  Pending: { color: "orange", label: "Waiting for a decision" },
  Approved: { color: "green", label: "Approved" },
  Declined: { color: "red", label: "Declined" },
  Cancelled: { color: "default", label: "Cancelled" },
};

interface RequestForm {
  kind: "ExtraGuards" | "ScheduleChange";
  siteId: string;
  dates: [Dayjs, Dayjs];
  times?: [Dayjs, Dayjs];
  guardsNeeded?: number;
  permanent?: boolean;
  reason: string;
  details?: string;
}

export function ManpowerView() {
  const { message, modal } = App.useApp();
  const requests = useManpower();
  const sites = useSites();
  const create = useCreateManpower();
  const cancel = useCancelManpower();
  const [open, setOpen] = useState(false);
  const [form] = Form.useForm<RequestForm>();
  const kind = Form.useWatch("kind", form);
  const { values: filters, set: setFilters, clear: clearFilters, active: filtersActive } = useUrlFilters(FILTER_DEFAULTS);

  const rows = useMemo(() => {
    const term = filters.q.trim().toLowerCase();
    return (requests.data ?? []).filter(
      (r) =>
        (filters.status === "all" || r.status === filters.status) &&
        (filters.site === "all" || r.siteName === filters.site) &&
        (!term || `${r.reason} ${r.details ?? ""}`.toLowerCase().includes(term)),
    );
  }, [requests.data, filters.q, filters.status, filters.site]);

  async function submit(values: RequestForm) {
    try {
      await create.mutateAsync({
        kind: values.kind,
        siteId: values.siteId,
        fromDate: values.dates[0].format("YYYY-MM-DD"),
        toDate: values.dates[1].format("YYYY-MM-DD"),
        startTime: values.times ? values.times[0].format("HH:mm:ss") : null,
        endTime: values.times ? values.times[1].format("HH:mm:ss") : null,
        guardsNeeded: values.kind === "ExtraGuards" ? (values.guardsNeeded ?? 1) : 0,
        permanent: values.kind === "ScheduleChange" && !!values.permanent,
        reason: values.reason,
        details: values.details ?? null,
      });
      message.success("Your request was sent.");
      setOpen(false);
      form.resetFields();
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  }

  return (
    <div className="cp-card p-4 sm:p-6">
      <PageHeader
        title="Manpower requests"
        description="Ask your agency for extra guards or a change of schedule, and follow each request."
        actions={
          <>
            <div className="flex flex-wrap gap-2">
              <Button icon={<DownloadOutlined />} href={`/api/export/manpower${filters.status === "all" ? "" : `?status=${filters.status}`}`}>
                Export CSV
              </Button>
              <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpen(true)}>
                New request
              </Button>
            </div>
          </>
        }
      />

      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Input
          allowClear
          className="max-w-xs"
          prefix={<SearchOutlined />}
          placeholder="Search reason or details"
          value={filters.q}
          onChange={(e) => setFilters({ q: e.target.value })}
        />
        <Select
          className="min-w-44"
          value={filters.status}
          onChange={(status) => setFilters({ status })}
          options={[{ value: "all", label: "All statuses" }, ...(Object.keys(STATUS) as ManpowerStatus[]).map((s) => ({ value: s, label: STATUS[s].label }))]}
        />
        <Select
          className="min-w-44"
          value={filters.site}
          onChange={(site) => setFilters({ site })}
          options={[{ value: "all", label: "All properties" }, ...(sites.data ?? []).map((s) => ({ value: s.name, label: s.name }))]}
        />
        <Button disabled={!filtersActive} onClick={clearFilters}>
          Clear filters
        </Button>
      </div>

      <FitTable<ManpowerRequest>
        rowKey="id"
        size="small"
        loading={requests.isLoading}
        dataSource={rows}
        locale={{
          emptyText: (
            <Empty description={filtersActive ? "No requests match these filters." : "No requests yet."}>
              {filtersActive ? <Button onClick={clearFilters}>Clear filters</Button> : null}
            </Empty>
          ),
        }}
        pagination={{ pageSize: 20, hideOnSinglePage: true }}
        columns={[
          {
            title: "Request",
            render: (_, r) => (
              <div>
                <div className="font-medium">
                  {r.kind === "ExtraGuards" ? `${r.guardsNeeded} extra guard${r.guardsNeeded === 1 ? "" : "s"}` : r.permanent ? "Permanent schedule change" : "Temporary schedule change"}
                </div>
                <div className="text-xs text-gray-500">{r.reason}</div>
              </div>
            ),
          },
          { title: "Property", dataIndex: "siteName" },
          {
            title: "When",
            render: (_, r) => (
              <div>
                <div>{r.fromDate === r.toDate ? r.fromDate : `${r.fromDate} → ${r.toDate}`}</div>
                {r.startTime && r.endTime ? <div className="text-xs text-gray-500">{r.startTime.slice(0, 5)}–{r.endTime.slice(0, 5)}</div> : null}
              </div>
            ),
          },
          {
            title: "Status",
            render: (_, r) => (
              <div>
                <Tag color={STATUS[r.status].color}>{STATUS[r.status].label}</Tag>
                {r.decisionNote ? <div className="text-xs text-gray-500">{r.decisionNote}</div> : null}
              </div>
            ),
          },
          {
            title: "",
            render: (_, r) =>
              r.status === "Pending" ? (
                <Button
                  size="small"
                  onClick={() =>
                    modal.confirm({
                      title: "Cancel this request?",
                      onOk: async () => {
                        try {
                          await cancel.mutateAsync(r.id);
                        } catch (e) {
                          message.error(e instanceof Error ? e.message : "The request failed.");
                        }
                      },
                    })
                  }
                >
                  Cancel
                </Button>
              ) : null,
          },
        ]}
      />

      <Modal title="New manpower request" open={open} okText="Send request" confirmLoading={create.isPending} onCancel={() => setOpen(false)} onOk={() => form.submit()} destroyOnHidden>
        <Form form={form} layout="vertical" requiredMark={false} onFinish={submit} initialValues={{ kind: "ExtraGuards", guardsNeeded: 1, permanent: false, dates: [dayjs().add(1, "day"), dayjs().add(1, "day")] }}>
          <Form.Item name="kind">
            <Radio.Group
              options={[
                { value: "ExtraGuards", label: "Extra guards" },
                { value: "ScheduleChange", label: "Schedule change" },
              ]}
            />
          </Form.Item>
          <Form.Item label="Property" name="siteId" rules={[{ required: true, message: "Choose a property." }]}>
            <Select placeholder="Choose a property" options={(sites.data ?? []).map((s) => ({ value: s.id, label: s.name }))} />
          </Form.Item>
          <Form.Item label="Dates" name="dates" rules={[{ required: true, message: "Choose the dates." }]}>
            <MobileRangePicker className="w-full" disabledDate={(d) => d.isBefore(dayjs(), "day")} />
          </Form.Item>
          <Form.Item label="Hours (optional)" name="times">
            <TimePicker.RangePicker className="w-full" format="HH:mm" minuteStep={15} />
          </Form.Item>
          {kind !== "ScheduleChange" ? (
            <Form.Item label="How many guards?" name="guardsNeeded" rules={[{ required: true, type: "number", min: 1, max: 200, message: "Between 1 and 200." }]}>
              <InputNumber className="w-full" min={1} max={200} />
            </Form.Item>
          ) : (
            <Form.Item name="permanent">
              <Radio.Group
                options={[
                  { value: false, label: "Only for these dates" },
                  { value: true, label: "Permanent change" },
                ]}
              />
            </Form.Item>
          )}
          <Form.Item label="Reason" name="reason" rules={[{ required: true, min: 3, message: "Say why you need this." }]}>
            <Input maxLength={1000} placeholder="For example: town fiesta, rush coverage" />
          </Form.Item>
          <Form.Item label={kind === "ScheduleChange" ? "What should change?" : "Details (optional)"} name="details" rules={kind === "ScheduleChange" ? [{ required: true, message: "Describe the change." }] : []}>
            <Input.TextArea rows={3} maxLength={2000} />
          </Form.Item>
        </Form>
      </Modal>
    </div>
  );
}
