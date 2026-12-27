"use client";

import { DownloadOutlined, PlusOutlined, SearchOutlined } from "@ant-design/icons";
import { App, AutoComplete, Button, Empty, Form, Input, InputNumber, Modal, Radio, Select, Switch, Tag, TimePicker } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import { useMemo, useState } from "react";
import { PageHeader } from "@/components/page-header";
import { useCancelManpower, useManpower, useManpowerOptions, useSaveManpower, useSites } from "@/lib/queries";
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
  dates: [Dayjs, Dayjs];
  times?: [Dayjs, Dayjs] | null;
  position?: string;
  armed?: boolean;
  guardsNeeded?: number;
  permanent?: boolean;
  reason: string;
  details?: string;
}

const blankForm = (): RequestForm => ({
  kind: "ExtraGuards",
  dates: [dayjs().add(1, "day"), dayjs().add(1, "day")],
  armed: false,
  guardsNeeded: 1,
  permanent: false,
  reason: "",
});

const time = (value: string) => dayjs(`2000-01-01T${value}`);

const formOf = (r: ManpowerRequest): RequestForm => ({
  kind: r.kind,
  dates: [dayjs(r.fromDate), dayjs(r.toDate)],
  times: r.startTime && r.endTime ? [time(r.startTime), time(r.endTime)] : null,
  position: r.position ?? undefined,
  armed: r.armed,
  guardsNeeded: r.guardsNeeded || 1,
  permanent: r.permanent,
  reason: r.reason,
  details: r.details ?? undefined,
});

export function ManpowerView() {
  const { message, modal } = App.useApp();
  const requests = useManpower();
  const sites = useSites();
  const save = useSaveManpower();
  const cancel = useCancelManpower();
  const [open, setOpen] = useState(false);
  const [editing, setEditing] = useState<ManpowerRequest | null>(null);
  const options = useManpowerOptions(open);
  const [form] = Form.useForm<RequestForm>();
  const kind = Form.useWatch("kind", form);

  function openForm(request: ManpowerRequest | null) {
    setEditing(request);
    form.resetFields();
    form.setFieldsValue(request ? formOf(request) : blankForm());
    setOpen(true);
  }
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

  // Only requests made before the form dropped the property have one.
  const hasProperties = (requests.data ?? []).some((r) => (sites.data ?? []).some((s) => s.name === r.siteName));

  async function submit(values: RequestForm) {
    const extra = values.kind === "ExtraGuards";
    try {
      await save.mutateAsync({
        id: editing?.id,
        kind: values.kind,
        fromDate: values.dates[0].format("YYYY-MM-DD"),
        toDate: values.dates[1].format("YYYY-MM-DD"),
        startTime: values.times ? values.times[0].format("HH:mm:ss") : null,
        endTime: values.times ? values.times[1].format("HH:mm:ss") : null,
        position: extra ? (values.position?.trim() || null) : null,
        armed: extra && !!values.armed,
        guardsNeeded: extra ? (values.guardsNeeded ?? 1) : 0,
        permanent: values.kind === "ScheduleChange" && !!values.permanent,
        reason: values.reason,
        details: values.details ?? null,
      });
      message.success(editing ? "Request updated." : "Your request was sent.");
      setOpen(false);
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
              <Button type="primary" icon={<PlusOutlined />} onClick={() => openForm(null)}>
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
        {hasProperties ? (
          <Select
            className="min-w-44"
            value={filters.site}
            onChange={(site) => setFilters({ site })}
            options={[{ value: "all", label: "All properties" }, ...(sites.data ?? []).map((s) => ({ value: s.name, label: s.name }))]}
          />
        ) : null}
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
        expandable={{
          rowExpandable: (r) => r.guards.length > 0,
          expandedRowRender: (r) => (
            <div>
              {r.guards.map((g) => (
                <div key={g.employeeId} className="flex flex-wrap gap-x-3">
                  <span>{g.name}</span>
                  <span className="text-gray-500">{`${g.startDate} → ${g.endDate ?? "open"}`}</span>
                </div>
              ))}
            </div>
          ),
        }}
        columns={[
          {
            title: "Request",
            render: (_, r) => (
              <div>
                <div className="font-medium">
                  {r.kind === "ExtraGuards" ? `${r.guardsNeeded} extra guard${r.guardsNeeded === 1 ? "" : "s"}` : r.permanent ? "Permanent schedule change" : "Temporary schedule change"}
                </div>
                {r.position || r.armed ? <div className="text-xs">{[r.position, r.armed && "Armed"].filter(Boolean).join(" · ")}</div> : null}
                <div className="text-xs text-gray-500">{r.reason}</div>
              </div>
            ),
          },
          ...(hasProperties ? [{ title: "Property", dataIndex: "siteName" }] : []),
          {
            title: "When",
            render: (_, r) => (
              <div>
                <div>{r.fromDate === r.toDate ? r.fromDate : `${r.fromDate} → ${r.toDate}`}</div>
                {r.startTime && r.endTime ? (
                  <div className="text-xs text-gray-500">
                    {r.startTime.slice(0, 5)}–{r.endTime.slice(0, 5)}
                  </div>
                ) : null}
              </div>
            ),
          },
          {
            title: "Status",
            render: (_, r) => (
              <div>
                <Tag color={STATUS[r.status].color}>{STATUS[r.status].label}</Tag>
                {r.status === "Approved" && r.kind === "ExtraGuards" ? (
                  <div className="text-xs text-gray-500">
                    {r.guards.length} of {r.guardsNeeded} deployed
                  </div>
                ) : null}
              </div>
            ),
          },
          { title: "Company comment", dataIndex: "decisionNote", render: (note: string | null) => note ?? "—" },
          {
            title: "",
            render: (_, r) =>
              r.status === "Pending" ? (
                <div className="flex justify-end gap-2">
                  <Button size="small" onClick={() => openForm(r)}>
                    Edit
                  </Button>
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
                </div>
              ) : null,
          },
        ]}
      />

      <Modal
        title={editing ? "Edit manpower request" : "New manpower request"}
        open={open}
        okText={editing ? "Save changes" : "Send request"}
        confirmLoading={save.isPending}
        onCancel={() => setOpen(false)}
        onOk={() => form.submit()}
        destroyOnHidden
      >
        <Form form={form} layout="vertical" requiredMark={false} onFinish={submit}>
          <Form.Item name="kind">
            <Radio.Group
              options={[
                { value: "ExtraGuards", label: "Extra guards" },
                { value: "ScheduleChange", label: "Schedule change" },
              ]}
            />
          </Form.Item>
          <Form.Item label="Dates" name="dates" rules={[{ required: true, message: "Choose the dates." }]}>
            <MobileRangePicker className="w-full" disabledDate={(d) => d.isBefore(dayjs(), "day")} />
          </Form.Item>
          <Form.Item label="Hours (optional)" name="times">
            <TimePicker.RangePicker className="w-full" format="HH:mm" minuteStep={15} />
          </Form.Item>
          {kind !== "ScheduleChange" ? (
            <div className="flex flex-wrap gap-x-4">
              <Form.Item label="Type of guard (optional)" name="position" className="min-w-52 flex-1">
                <AutoComplete maxLength={100} allowClear options={(options.data?.positions ?? []).map((p) => ({ value: p }))} placeholder="Any" />
              </Form.Item>
              <Form.Item label="Armed" name="armed" valuePropName="checked">
                <Switch />
              </Form.Item>
            </div>
          ) : null}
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
