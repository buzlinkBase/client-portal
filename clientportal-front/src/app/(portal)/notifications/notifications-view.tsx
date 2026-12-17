"use client";

import { SearchOutlined } from "@ant-design/icons";
import { Button, Empty, Input, List, Segmented, Select, Spin } from "antd";
import dayjs from "dayjs";
import { useRouter } from "next/navigation";
import { useMemo } from "react";
import { PageHeader } from "@/components/page-header";
import { useMarkNotificationsRead, useNotificationHistory } from "@/lib/queries";
import type { PortalNotification } from "@/lib/types";
import { useUrlFilters } from "@/lib/use-url-filters";

const DEFAULTS = { q: "", show: "all", type: "all" };

export function NotificationsView() {
  const router = useRouter();
  const history = useNotificationHistory();
  const markRead = useMarkNotificationsRead();
  const { values, set, clear, active } = useUrlFilters(DEFAULTS);

  const all = useMemo(() => history.data?.items ?? [], [history.data]);
  const types = useMemo(() => [...new Set(all.map((n) => n.type))].sort(), [all]);

  const visible = useMemo(() => {
    const term = values.q.trim().toLowerCase();
    return all.filter(
      (n) =>
        (values.show !== "unread" || !n.read) &&
        (values.type === "all" || n.type === values.type) &&
        (!term || `${n.title} ${n.body ?? ""}`.toLowerCase().includes(term)),
    );
  }, [all, values.q, values.show, values.type]);

  function openItem(item: PortalNotification) {
    if (!item.read) markRead.mutate([item.id]);
    if (item.link) router.push(item.link);
  }

  return (
    <div className="cp-card p-4 sm:p-6">
      <PageHeader
        title="Notifications"
        description="Everything you have been told about, newest first."
        actions={
          <>
            <Button disabled={!history.data?.unread} onClick={() => markRead.mutate(null)}>
              Mark all read
            </Button>
          </>
        }
      />

      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Input
          allowClear
          className="max-w-xs"
          prefix={<SearchOutlined />}
          placeholder="Search notifications"
          value={values.q}
          onChange={(e) => set({ q: e.target.value })}
        />
        <Segmented
          value={values.show}
          onChange={(show) => set({ show: String(show) })}
          options={[
            { value: "all", label: "All" },
            { value: "unread", label: `Unread (${history.data?.unread ?? 0})` },
          ]}
        />
        <Select
          className="min-w-40"
          value={values.type}
          onChange={(type) => set({ type })}
          options={[{ value: "all", label: "All types" }, ...types.map((t) => ({ value: t, label: t }))]}
        />
        <Button disabled={!active} onClick={clear}>
          Clear filters
        </Button>
      </div>

      {history.isLoading ? <Spin /> : null}
      {!history.isLoading && visible.length === 0 ? (
        <Empty description={active ? "No notifications match these filters." : "You have no notifications."}>
          {active ? <Button onClick={clear}>Clear filters</Button> : null}
        </Empty>
      ) : (
        <List
          dataSource={visible}
          renderItem={(item) => (
            <List.Item className={item.link ? "cursor-pointer" : ""} onClick={() => openItem(item)}>
              <div className="w-full">
                <div className={item.read ? "text-gray-600" : "font-medium"}>{item.title}</div>
                {item.body ? <div className="text-sm text-gray-500">{item.body}</div> : null}
                <div className="mt-1 text-xs text-gray-400">{dayjs(item.createdAt).format("MMM D, YYYY h:mm A")}</div>
              </div>
            </List.Item>
          )}
        />
      )}
    </div>
  );
}
