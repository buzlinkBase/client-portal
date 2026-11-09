"use client";

import { SearchOutlined } from "@ant-design/icons";
import { Alert, Button, Empty, Input, Segmented, Table, Tag } from "antd";
import dayjs, { type Dayjs } from "dayjs";
import { useEffect, useState } from "react";
import { MobileRangePicker } from "@/components/mobile-range-picker";
import { useAuditLog } from "@/lib/queries";
import type { AuditEntry, AuditKind } from "@/lib/types";

const DATE = "YYYY-MM-DD";
const PAGE_SIZE = 25;

const KINDS: { value: AuditKind | "all"; label: string }[] = [
  { value: "all", label: "All" },
  { value: "changes", label: "Changes" },
  { value: "access", label: "Users & sign-ins" },
  { value: "views", label: "Views & exports" },
];

const ACTION: Record<string, { label: string; color: string }> = {
  CREATE: { label: "Created", color: "green" },
  UPDATE: { label: "Changed", color: "blue" },
  DELETE: { label: "Deleted", color: "red" },
  LOGIN: { label: "Signed in", color: "cyan" },
  LOGOUT: { label: "Signed out", color: "default" },
  VIEW: { label: "Opened", color: "purple" },
  EXPORT: { label: "Exported", color: "geekblue" },
  APPROVE: { label: "Approved", color: "green" },
  REJECT: { label: "Declined", color: "red" },
};

/** "true"/"false" read as Yes/No; long ids are shortened; empty values show a dash. */
function value(text: string | null) {
  if (text === null || text === "") return <span className="text-gray-400">—</span>;
  if (text === "true") return "Yes";
  if (text === "false") return "No";
  return text.length > 80 ? `${text.slice(0, 77)}…` : text;
}

function useDebounced<T>(input: T, delay = 400) {
  const [output, setOutput] = useState(input);
  useEffect(() => {
    const timer = setTimeout(() => setOutput(input), delay);
    return () => clearTimeout(timer);
  }, [input, delay]);
  return output;
}

/**
 * Everything done in the client's portal and to its records: changes (by the client's people and by the agency), who was invited or given
 * access, sign-ins, and documents opened or lists exported. For Client Admins.
 */
export function ActivityView() {
  const [range, setRange] = useState<[Dayjs, Dayjs]>([dayjs().subtract(29, "day"), dayjs()]);
  const [kind, setKind] = useState<AuditKind | "all">("all");
  const [searchText, setSearchText] = useState("");
  const search = useDebounced(searchText.trim());
  const [page, setPage] = useState(1);

  const log = useAuditLog({
    from: range[0].format(DATE),
    to: range[1].format(DATE),
    kind: kind === "all" ? undefined : kind,
    search: search || undefined,
    page,
    pageSize: PAGE_SIZE,
  });
  const filtered = kind !== "all" || !!searchText;

  return (
    <div className="rounded-xl bg-white p-4 sm:p-6">
      <h1 className="m-0 text-xl font-semibold">Activity log</h1>
      <p className="mt-0 mb-4 text-sm text-gray-500">
        Who did what in your portal and to your records: changes by your people and by the agency, users and sign-ins, and documents opened or lists exported.
      </p>

      <div className="mb-3 flex flex-wrap items-center gap-2">
        <div className="overflow-x-auto">
          <Segmented
            value={kind}
            options={KINDS}
            onChange={(next) => {
              setKind(next as AuditKind | "all");
              setPage(1);
            }}
          />
        </div>
        <MobileRangePicker
          value={range}
          allowClear={false}
          onChange={(next) => {
            if (next?.[0] && next[1]) {
              setRange([next[0], next[1]]);
              setPage(1);
            }
          }}
        />
        <Input
          allowClear
          className="max-w-xs"
          prefix={<SearchOutlined />}
          placeholder="Search what or who"
          value={searchText}
          onChange={(e) => {
            setSearchText(e.target.value);
            setPage(1);
          }}
        />
        <Button
          disabled={!filtered}
          onClick={() => {
            setKind("all");
            setSearchText("");
            setPage(1);
          }}
        >
          Clear filters
        </Button>
      </div>

      {log.isError ? (
        <Alert type="error" showIcon title={log.error instanceof Error ? log.error.message : "The activity log could not be loaded."} />
      ) : (
        <Table<AuditEntry>
          rowKey="id"
          size="small"
          loading={log.isLoading}
          dataSource={log.data?.items ?? []}
          scroll={{ x: "max-content" }}
          className="[&_.row-bad>td]:bg-red-500/10!"
          rowClassName={(e) => (e.status === "FAILED" ? "row-bad" : "")}
          pagination={{ current: page, pageSize: PAGE_SIZE, total: log.data?.total ?? 0, showSizeChanger: false, hideOnSinglePage: true, onChange: setPage }}
          expandable={{
            rowExpandable: (e) => e.changes.length > 0 || !!e.ipAddress,
            expandedRowRender: (e) => <Details entry={e} />,
          }}
          locale={{
            emptyText: <Empty description={filtered ? "No activity matches these filters." : "No activity in these dates."} />,
          }}
          columns={[
            {
              title: "When",
              render: (_, e) => (
                <div className="whitespace-nowrap">
                  <div>{dayjs(e.timestamp).format("MMM D, YYYY")}</div>
                  <div className="text-xs text-gray-500">{dayjs(e.timestamp).format("h:mm A")}</div>
                </div>
              ),
            },
            { title: "Who", render: (_, e) => e.userName ?? <span className="text-gray-400">System</span> },
            {
              title: "What",
              render: (_, e) => (
                <div className="flex flex-wrap items-center gap-2">
                  <Tag color={ACTION[e.action]?.color ?? "default"} className="m-0">
                    {ACTION[e.action]?.label ?? e.action}
                  </Tag>
                  <span>{e.description}</span>
                  {e.status === "FAILED" ? <Tag color="red">Failed</Tag> : null}
                </div>
              ),
            },
            { title: "Area", dataIndex: "area" },
          ]}
        />
      )}
    </div>
  );
}

function Details({ entry }: { entry: AuditEntry }) {
  return (
    <div className="flex flex-col gap-2">
      {entry.changes.length > 0 ? (
        <Table
          rowKey="property"
          size="small"
          pagination={false}
          dataSource={entry.changes}
          columns={[
            { title: "Field", dataIndex: "property" },
            { title: "Before", render: (_, c) => value(c.oldValue) },
            { title: "After", render: (_, c) => value(c.newValue) },
          ]}
        />
      ) : null}
      {entry.ipAddress ? <span className="text-xs text-gray-500">From {entry.ipAddress}</span> : null}
    </div>
  );
}
