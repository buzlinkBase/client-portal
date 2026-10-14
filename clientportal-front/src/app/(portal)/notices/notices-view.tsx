"use client";

import { PushpinFilled } from "@ant-design/icons";
import { Empty, Spin } from "antd";
import dayjs from "dayjs";
import { useNotices } from "@/lib/queries";

export function NoticesView() {
  const notices = useNotices();

  return (
    <div className="flex flex-col gap-3">
      <h1 className="m-0 text-xl font-semibold">Notices</h1>
      {notices.isLoading ? <Spin /> : null}
      {notices.data?.length === 0 ? (
        <div className="rounded-xl bg-white p-6">
          <Empty description="No notices right now." />
        </div>
      ) : null}
      {notices.data?.map((n) => (
        <article key={n.id} className="rounded-xl bg-white p-4 sm:p-6">
          <h2 className="m-0 text-base font-semibold">
            {n.pinned ? <PushpinFilled className="mr-1 text-[#1DA081]" /> : null}
            {n.title}
          </h2>
          <div className="mb-2 text-xs text-gray-500">{dayjs(n.publishAt).format("MMM D, YYYY")}</div>
          {/* Rendered as plain text with line breaks: notice text is never treated as HTML. */}
          <p className="m-0 whitespace-pre-wrap">{n.body}</p>
        </article>
      ))}
    </div>
  );
}
