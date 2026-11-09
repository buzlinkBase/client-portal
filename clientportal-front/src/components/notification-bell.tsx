"use client";

import { BellOutlined } from "@ant-design/icons";
import { Badge, Button, Empty, List, Popover } from "antd";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { useMarkNotificationsRead, useNotifications } from "@/lib/queries";
import type { PortalNotification } from "@/lib/types";

const when = (iso: string) => new Date(iso).toLocaleString(undefined, { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" });

export function NotificationBell() {
  const router = useRouter();
  const [open, setOpen] = useState(false);
  const { data } = useNotifications();
  const markRead = useMarkNotificationsRead();
  const items = data?.items ?? [];

  function openItem(item: PortalNotification) {
    if (!item.read) markRead.mutate([item.id]);
    setOpen(false);
    if (item.link) router.push(item.link);
  }

  const content = (
    <div className="w-[min(20rem,calc(100vw-3rem))]">
      <div className="mb-2 flex items-center justify-between">
        <span className="font-medium">Notifications</span>
        <Button size="small" type="link" disabled={!data?.unread} onClick={() => markRead.mutate(null)}>
          Mark all read
        </Button>
      </div>
      {items.length === 0 ? (
        <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Nothing new" />
      ) : (
        <List
          size="small"
          dataSource={items}
          className="max-h-96 overflow-y-auto"
          renderItem={(item) => (
            <List.Item className="cursor-pointer" onClick={() => openItem(item)}>
              <div className="w-full">
                <div className={item.read ? "text-gray-600" : "font-medium"}>{item.title}</div>
                {item.body ? <div className="text-xs text-gray-500">{item.body}</div> : null}
                <div className="mt-1 text-xs text-gray-400">{when(item.createdAt)}</div>
              </div>
            </List.Item>
          )}
        />
      )}
      <div className="mt-2 text-center">
        <Button
          size="small"
          type="link"
          onClick={() => {
            setOpen(false);
            router.push("/notifications");
          }}
        >
          See all notifications
        </Button>
      </div>
    </div>
  );

  return (
    <Popover content={content} trigger="click" placement="bottomRight" open={open} onOpenChange={setOpen}>
      <Badge count={data?.unread ?? 0} size="small" overflowCount={99}>
        <Button aria-label="Notifications" icon={<BellOutlined />} />
      </Badge>
    </Popover>
  );
}
