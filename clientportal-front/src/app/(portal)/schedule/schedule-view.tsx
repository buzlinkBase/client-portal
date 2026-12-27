"use client";

import { SearchOutlined, SendOutlined } from "@ant-design/icons";
import { Alert, App, Button, Empty, Input, Modal, Select, Space, Tabs, Tag, Tooltip } from "antd";
import dayjs from "dayjs";
import { useState } from "react";
import { FitTable } from "@/components/fit-table";
import { MobileRangePicker } from "@/components/mobile-range-picker";
import { PageHeader } from "@/components/page-header";
import { fetchScheduleRequest, useScheduleGrid, useScheduleRequests, useSubmitSchedule, useUpdateSchedule } from "@/lib/schedule-queries";
import type { ScheduleDay, SchedulePerson, ScheduleRequest, ScheduleRequestDetail } from "@/lib/types";
import { useUrlFilters } from "@/lib/use-url-filters";
import { ScheduleRequests } from "./schedule-requests";

const ISO = "YYYY-MM-DD";
const MAX_DAYS = 31;
/** The choice that asks for a day to be cleared; shift ids are GUIDs, so it can't clash with one. */
const CLEAR = "clear";
/** The choice that takes days out of what is being sent. */
const REMOVE = "remove";

const keyOf = (employeeId: string, date: string) => `${employeeId}|${date}`;
/** Days that can be picked: today or later, the guard is on your property, and nobody else's change is waiting. */
const isOpen = (day: ScheduleDay) => day.open && (!day.pending || day.pending.mine);

export function ScheduleView() {
  const { message, modal } = App.useApp();
  const [range, setRange] = useState<[string, string]>(() => [dayjs().format(ISO), dayjs().add(6, "day").format(ISO)]);
  const [propertyId, setPropertyId] = useState<string>();
  const [term, setTerm] = useState("");
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set());
  /** Changes not sent yet: the cell's key to the chosen shift, or CLEAR. */
  const [drafts, setDrafts] = useState<ReadonlyMap<string, string>>(new Map());
  const [sending, setSending] = useState(false);
  const [note, setNote] = useState("");
  /** The waiting request being changed; its days are the drafts. */
  const [editing, setEditing] = useState<(ScheduleRequestDetail & { sentAt: string }) | null>(null);

  const grid = useScheduleGrid(range[0], range[1], propertyId);
  const submit = useSubmitSchedule();
  const update = useUpdateSchedule();
  const { values, set } = useUrlFilters({ tab: "schedule" });
  const waiting = (useScheduleRequests().data ?? []).filter((r) => r.status === "ForApproval").length;

  const dates: string[] = [];
  for (let day = dayjs(range[0]); !day.isAfter(range[1], "day"); day = day.add(1, "day")) dates.push(day.format(ISO));
  const people = grid.data?.people ?? [];
  const shifts = grid.data?.shifts ?? [];
  // A request may hold a shift the company has since stopped offering, or a guard outside the dates shown.
  const shiftName = new Map<string, string>([
    ...(editing?.cells ?? []).flatMap((c) => (c.timeShiftId ? [[c.timeShiftId, c.shiftName ?? "Shift"] as const] : [])),
    ...shifts.map((shift) => [shift.id, shift.name] as const),
  ]);
  const personName = new Map<string, string>([
    ...(editing?.cells ?? []).map((c) => [c.employeeId, c.name] as const),
    ...people.map((person) => [person.employeeId, person.name] as const),
  ]);
  const draftName = (choice: string) => (choice === CLEAR ? "Regular" : (shiftName.get(choice) ?? "Shift"));
  const shown = people.filter((person) => `${person.name} ${person.employeeNo}`.toLowerCase().includes(term.trim().toLowerCase()));

  /** Selects every key, or clears them all when they are all selected already. */
  function toggle(keys: string[]) {
    if (keys.length === 0) return;
    setSelected((current) => {
      const next = new Set(current);
      const all = keys.every((key) => next.has(key));
      for (const key of keys) {
        if (all) next.delete(key);
        else next.add(key);
      }
      return next;
    });
  }

  const openKeys = (rows: SchedulePerson[], date?: string) =>
    rows.flatMap((person) => person.days.filter((day) => isOpen(day) && (!date || day.date === date)).map((day) => keyOf(person.employeeId, day.date)));

  function assign(choice: string) {
    setDrafts((current) => {
      const next = new Map(current);
      for (const key of selected) {
        if (choice === REMOVE) next.delete(key);
        else next.set(key, choice);
      }
      return next;
    });
    setSelected(new Set());
  }

  function changeRange(from: string, to: string) {
    if (dayjs(to).diff(from, "day") >= MAX_DAYS) {
      message.warning(`Choose at most ${MAX_DAYS} days.`);
      return;
    }
    setRange([from, to]);
    setSelected(new Set());
  }

  function removeDraft(key: string) {
    setDrafts((current) => {
      const next = new Map(current);
      next.delete(key);
      return next;
    });
  }

  function stopEditing() {
    setEditing(null);
    setDrafts(new Map());
    setSelected(new Set());
    setNote("");
  }

  async function openRequest(request: ScheduleRequest) {
    try {
      const detail = await fetchScheduleRequest(request.id);
      setEditing({ ...detail, sentAt: request.createdAt });
      setDrafts(new Map(detail.cells.map((c) => [keyOf(c.employeeId, c.payrollDate), c.timeShiftId ?? CLEAR])));
      setNote(detail.note ?? "");
      setSelected(new Set());
      setPropertyId(undefined);
      if (request.fromDate && request.toDate) setRange([request.fromDate, request.toDate]);
      set({ tab: "schedule" });
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  }

  function edit(request: ScheduleRequest) {
    if (!editing && drafts.size > 0)
      modal.confirm({ title: "Discard the changes you haven't sent?", okText: "Discard", onOk: () => openRequest(request) });
    else void openRequest(request);
  }

  async function send() {
    const cells = [...drafts].map(([key, choice]) => {
      const [employeeId, payrollDate] = key.split("|");
      return { employeeId, payrollDate, timeShiftId: choice === CLEAR ? null : choice };
    });
    try {
      if (editing) await update.mutateAsync({ id: editing.id, cells, note: note.trim() || undefined });
      else await submit.mutateAsync({ cells, note: note.trim() || undefined });
      message.success(editing ? "Request updated." : "Sent for approval.");
      stopEditing();
      setSending(false);
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  }

  function cell(person: SchedulePerson, day: ScheduleDay | undefined) {
    if (!day) return null;
    const key = keyOf(person.employeeId, day.date);
    const draft = drafts.get(key);
    const open = isOpen(day);
    const picked = selected.has(key);
    const current = day.shiftName ?? "Regular";
    const next = draft === undefined ? null : draftName(draft);
    // The request being edited is shown by the drafts, so its own "waiting" tag would repeat or contradict them.
    const pending = day.pending && day.pending.requestId !== editing?.id ? day.pending : null;
    const content = (
      <button
        type="button"
        disabled={!open}
        aria-pressed={picked}
        aria-label={`${person.name}, ${dayjs(day.date).format("MMM D")}`}
        onClick={() => toggle([key])}
        className={`flex min-h-11 w-full flex-col items-center justify-center rounded-lg border px-1 text-xs ${
          picked ? "border-primary bg-primary/15" : draft !== undefined ? "border-dashed border-primary" : "border-transparent"
        } ${open ? "cursor-pointer hover:bg-gray-500/10" : "cursor-default opacity-50"}`}
      >
        {!day.open && !day.shiftName ? (
          <span className="text-gray-500">–</span>
        ) : (
          <>
            <span className={next ? "font-semibold text-primary" : ""}>{next ?? current}</span>
            {pending && !next ? (
              <Tag color="orange" className="me-0">
                {pending.shiftName ?? "Regular"}
              </Tag>
            ) : null}
          </>
        )}
      </button>
    );
    const hint = pending
      ? pending.mine
        ? "Your change is waiting for approval."
        : "Someone else's change is waiting for approval."
      : day.fromDeployment
        ? "From a reliever or augmentation deployment."
        : null;
    return hint ? <Tooltip title={hint}>{content}</Tooltip> : content;
  }

  if (grid.data?.noProperties)
    return (
      <div className="cp-card p-4 sm:p-6">
        <PageHeader title="Schedule" description="Set the shifts of the guards on your properties." />
        <Empty description="No property is assigned to you yet. Ask your Client Admin to assign one in Client Admin, under Users." />
      </div>
    );

  return (
    <div className="flex flex-col gap-4">
      <div className="cp-card p-4 sm:p-6">
        <PageHeader
          title="Schedule"
          description="Select days, choose a shift, then send for approval. A guard's name selects the whole row, a date selects the column. Orange marks a change waiting for approval."
        />
        <Tabs
          activeKey={values.tab}
          onChange={(tab) => set({ tab })}
          items={[
            {
              key: "schedule",
              label: "Schedule",
              children: (
                <>
                  {grid.error ? <Alert type="error" showIcon className="mb-3" title={grid.error.message} /> : null}
                  {grid.data && shifts.length === 0 ? (
                    <Alert type="info" showIcon className="mb-3" title="The company hasn't offered any shift yet. You can only clear days until it does." />
                  ) : null}

                  {editing ? (
                    <div className="mb-3">
                      <Alert
                        type="info"
                        showIcon
                        title={`Editing your request of ${dayjs(editing.sentAt).format("MMM D, YYYY h:mm A")}`}
                        description={
                          <>
                            <p className="mt-0 mb-2">Select days to add or change them. Close a day below to take it out of the request.</p>
                            <div className="flex max-h-40 flex-wrap gap-1 overflow-y-auto">
                              {[...drafts]
                                .map(([key, choice]) => {
                                  const [employeeId, date] = key.split("|");
                                  return { key, choice, date, name: personName.get(employeeId) ?? "Guard" };
                                })
                                .sort((a, b) => a.name.localeCompare(b.name) || a.date.localeCompare(b.date))
                                .map((day) => (
                                  <Tag key={day.key} closable onClose={() => removeDraft(day.key)} className="me-0">
                                    {day.name} · {dayjs(day.date).format("MMM D")} · {draftName(day.choice)}
                                  </Tag>
                                ))}
                            </div>
                            {drafts.size === 0 ? <p className="mt-2 mb-0">No day is left. Cancel, then withdraw the request under My requests.</p> : null}
                          </>
                        }
                      />
                    </div>
                  ) : null}

                  <div className="mb-3 flex flex-wrap items-center gap-2">
                    <MobileRangePicker
                      allowClear={false}
                      value={[dayjs(range[0]), dayjs(range[1])]}
                      onChange={(value) => value && changeRange(value[0].format(ISO), value[1].format(ISO))}
                      className="w-full sm:w-72"
                    />
                    <Select
                      allowClear
                      className="w-full sm:w-64"
                      aria-label="Property"
                      placeholder="All my properties"
                      value={propertyId}
                      onChange={(value) => {
                        setPropertyId(value);
                        setSelected(new Set());
                      }}
                      options={(grid.data?.properties ?? []).map((property) => ({ value: property.id, label: property.name }))}
                    />
                    <Input allowClear className="w-full sm:max-w-56" prefix={<SearchOutlined />} placeholder="Search guard" value={term} onChange={(e) => setTerm(e.target.value)} />
                  </div>

                  <div className="mb-3 flex flex-wrap items-center gap-2">
                    <Select
                      className="w-full sm:w-72"
                      aria-label="Set the selected days to"
                      placeholder={selected.size > 0 ? `Set ${selected.size} selected to…` : "Select days first"}
                      disabled={selected.size === 0}
                      value={null}
                      onChange={assign}
                      popupMatchSelectWidth={false}
                      options={[
                        ...shifts.map((shift) => ({ value: shift.id, label: `${shift.name} (${shift.startTime.slice(0, 5)}–${shift.endTime.slice(0, 5)})` })),
                        { value: CLEAR, label: "Clear (regular schedule)" },
                        ...([...selected].some((key) => drafts.has(key))
                          ? [{ value: REMOVE, label: editing ? "Remove from the request" : "Undo the unsent change" }]
                          : []),
                      ]}
                    />
                    {selected.size > 0 ? (
                      <Button type="link" onClick={() => setSelected(new Set())}>
                        Clear selection
                      </Button>
                    ) : null}
                    <Space className="ml-auto">
                      {editing ? (
                        <Button onClick={stopEditing}>Cancel editing</Button>
                      ) : drafts.size > 0 ? (
                        <Button onClick={() => setDrafts(new Map())}>Discard</Button>
                      ) : null}
                      <Button type="primary" icon={<SendOutlined />} disabled={drafts.size === 0} onClick={() => setSending(true)}>
                        {editing ? "Save changes" : drafts.size > 0 ? `Send ${drafts.size} for approval` : "Send for approval"}
                      </Button>
                    </Space>
                  </div>

                  <FitTable<SchedulePerson>
                    rowKey="employeeId"
                    size="small"
                    loading={grid.isLoading}
                    dataSource={shown}
                    scroll={{ x: "max-content" }}
                    pagination={{ pageSize: 50, hideOnSinglePage: true }}
                    locale={{ emptyText: <Empty description={people.length > 0 ? "No guards match." : "No guards posted on your properties in these dates."} /> }}
                    columns={[
                      {
                        title: "Guard",
                        fixed: "left" as const,
                        width: 180,
                        render: (_, person) => (
                          <button type="button" className="cursor-pointer text-left" onClick={() => toggle(openKeys([person]))}>
                            <span className="block font-medium">{person.name}</span>
                            <span className="block text-xs text-gray-500">{person.employeeNo}</span>
                          </button>
                        ),
                      },
                      ...dates.map((date) => ({
                        key: date,
                        width: 96,
                        align: "center" as const,
                        title: (
                          <button type="button" className="w-full cursor-pointer" onClick={() => toggle(openKeys(shown, date))}>
                            <span className="block">{dayjs(date).format("ddd")}</span>
                            <span className="block text-xs">{dayjs(date).format("MMM D")}</span>
                          </button>
                        ),
                        render: (_: unknown, person: SchedulePerson) => cell(person, person.days.find((day) => day.date === date)),
                      })),
                    ]}
                  />
                </>
              ),
            },
            {
              key: "requests",
              label: (
                <span>
                  My requests {waiting > 0 ? <Tag color="orange">{waiting}</Tag> : null}
                </span>
              ),
              children: <ScheduleRequests onEdit={edit} />,
            },
          ]}
        />
      </div>

      <Modal
        title={`${editing ? "Save" : "Send"} ${drafts.size} ${drafts.size === 1 ? "day" : "days"}${editing ? " in this request" : " for approval"}`}
        open={sending}
        onCancel={() => setSending(false)}
        onOk={send}
        okText={editing ? "Save" : "Send"}
        confirmLoading={submit.isPending || update.isPending}
      >
        <p>The schedule changes once the company approves it.</p>
        <Input.TextArea rows={3} maxLength={500} placeholder="Note for the company (optional)" value={note} onChange={(e) => setNote(e.target.value)} />
      </Modal>
    </div>
  );
}
