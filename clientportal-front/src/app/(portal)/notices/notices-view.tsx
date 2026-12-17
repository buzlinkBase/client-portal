"use client";

import { PushpinFilled, SearchOutlined } from "@ant-design/icons";
import { Button, Empty, Input, Segmented, Spin } from "antd";
import dayjs from "dayjs";
import { useMemo } from "react";
import { PageHeader } from "@/components/page-header";
import { useNotices } from "@/lib/queries";
import { useUrlFilters } from "@/lib/use-url-filters";

const DEFAULTS = { q: "", show: "all" };

export function NoticesView() {
  const notices = useNotices();
  const { values, set, clear, active } = useUrlFilters(DEFAULTS);

  const visible = useMemo(() => {
    const term = values.q.trim().toLowerCase();
    return (notices.data ?? []).filter(
      (n) => (values.show !== "pinned" || n.pinned) && (!term || `${n.title} ${n.body}`.toLowerCase().includes(term)),
    );
  }, [notices.data, values.q, values.show]);

  const total = notices.data?.length ?? 0;

  return (
    <div className="flex flex-col gap-3">
      <PageHeader title="Notices" description="Announcements from your agency." />
      {total > 0 ? (
        <div className="flex flex-wrap items-center gap-2 cp-card p-3">
          <Input
            allowClear
            className="max-w-sm"
            prefix={<SearchOutlined />}
            placeholder="Search notices"
            value={values.q}
            onChange={(e) => set({ q: e.target.value })}
          />
          <Segmented
            value={values.show}
            onChange={(show) => set({ show: String(show) })}
            options={[
              { value: "all", label: "All" },
              { value: "pinned", label: "Pinned" },
            ]}
          />
          <Button disabled={!active} onClick={clear}>
            Clear filters
          </Button>
          <span className="text-xs text-gray-500">
            {visible.length} of {total}
          </span>
        </div>
      ) : null}
      {notices.isLoading ? <Spin /> : null}
      {!notices.isLoading && total === 0 ? (
        <div className="cp-card p-6">
          <Empty description="No notices right now." />
        </div>
      ) : null}
      {total > 0 && visible.length === 0 ? (
        <div className="cp-card p-6">
          <Empty description="No notices match these filters.">
            <Button onClick={clear}>Clear filters</Button>
          </Empty>
        </div>
      ) : null}
      {visible.map((n) => (
        <article key={n.id} className="cp-card p-4 sm:p-6">
          <h2 className="m-0 text-base font-semibold">
            {n.pinned ? <PushpinFilled className="mr-1 text-primary" /> : null}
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
