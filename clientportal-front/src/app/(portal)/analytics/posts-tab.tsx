"use client";

import { Alert, Card, Drawer, Empty, Skeleton, Table, Tag, Tooltip } from "antd";
import dayjs from "dayjs";
import { useState } from "react";
import { BarList } from "@/components/bar-list";
import { usePostReport, type AnalyticsFilters } from "@/lib/queries";
import type { PostReportRow } from "@/lib/types";
import { failure, span } from "./analytics-shared";

/** The server's limit on one report. */
const MAX_DAYS = 62;
const ROLE_COLOR = { Regular: "blue", Reliever: "gold", Augmentation: "purple" } as const;
const clock = (value: string | null) => (value ? dayjs(value).format("h:mm A") : "—");
const round1 = (n: number) => Math.round(n * 10) / 10;

/** Who was at each post location, when, and how many. */
export function PostsTab({ filters }: { filters: AnalyticsFilters }) {
  const earliest = dayjs(filters.to).subtract(MAX_DAYS - 1, "day").format("YYYY-MM-DD");
  const from = filters.from < earliest ? earliest : filters.from;
  const report = usePostReport(from, filters.to, filters.siteId);
  const [opened, setOpened] = useState<{ key: string; date: string }>();
  const today = dayjs().format("YYYY-MM-DD");

  if (report.isError) return <Alert type="error" showIcon title={failure(report.error)} />;
  if (!report.data) return <Skeleton active paragraph={{ rows: 8 }} title={false} />;

  const { rows, dates } = report.data;
  const openedRow = rows.find((r) => r.key === opened?.key);
  const averages = rows.map((r) => {
    const past = r.days.filter((d) => d.date <= today);
    const average = (pick: "due" | "reported") => (past.length ? round1(past.reduce((sum, d) => sum + d[pick], 0) / past.length) : 0);
    return { row: r, due: average("due"), reported: average("reported") };
  });

  return (
    <>
      {from !== filters.from ? <Alert type="info" showIcon title={`Post locations show at most ${MAX_DAYS} days: ${span(from, filters.to)}.`} /> : null}
      <Card title="Average guards a day" extra={<span className="text-xs text-gray-500">Green: clocked in · Red: on shift but not in</span>}>
        {rows.length === 0 ? (
          <Empty description="No post locations yet." />
        ) : (
          <BarList
            label="Average guards due and clocked in per day, by post location"
            rows={averages.map((a) => ({
              key: a.row.key,
              label: `${a.row.postName} · ${a.row.siteName}`,
              segments: [
                { value: a.reported, fill: "fill-emerald-500" },
                { value: Math.max(0, a.due - a.reported), fill: "fill-red-400" },
              ],
              display: `${a.reported} / ${a.due}`,
            }))}
          />
        )}
      </Card>
      <Card title="Day by day" extra={<span className="text-xs text-gray-500">Clocked in / on shift · select a figure to see who</span>}>
        <Table<PostReportRow>
          rowKey="key"
          size="small"
          dataSource={rows}
          pagination={false}
          scroll={{ x: "max-content" }}
          locale={{ emptyText: "No post locations yet." }}
          columns={[
            {
              title: "Post location",
              fixed: "left",
              render: (_, r) => (
                <div>
                  <div className="font-medium">{r.postName}</div>
                  <div className="text-xs text-gray-500">{r.siteName}</div>
                </div>
              ),
            },
            { title: "People", align: "right", render: (_, r) => r.people.length },
            ...dates.map((date, i) => ({
              key: date,
              align: "center" as const,
              title: dayjs(date).format("MMM D"),
              render: (_: unknown, r: PostReportRow) => {
                const d = r.days[i];
                if (!d?.deployed) return <span className="text-gray-400">—</span>;
                const future = date > today;
                return (
                  <Tooltip title={`${d.deployed} deployed, ${d.due} on shift${future ? "" : `, ${d.reported} clocked in`}. Select to see who.`}>
                    <button
                      type="button"
                      aria-label={`Who was at ${r.postName} on ${date}`}
                      className={`cursor-pointer border-0 bg-transparent p-0 font-[inherit] tabular-nums underline underline-offset-4 ${!future && d.reported < d.due ? "text-red-600" : "text-[inherit]"}`}
                      onClick={() => setOpened({ key: r.key, date })}
                    >
                      {future ? d.due : `${d.reported}/${d.due}`}
                    </button>
                  </Tooltip>
                );
              },
            })),
          ]}
        />
      </Card>

      <Drawer
        open={!!openedRow}
        onClose={() => setOpened(undefined)}
        size="large"
        title={openedRow && opened ? `${openedRow.postName} · ${openedRow.siteName} · ${dayjs(opened.date).format("ddd, MMM D, YYYY")}` : ""}
      >
        <Table
          rowKey="employeeId"
          size="small"
          pagination={false}
          scroll={{ x: "max-content" }}
          locale={{ emptyText: "Nobody was posted here that day." }}
          dataSource={(openedRow?.people ?? []).flatMap((p) => {
            const day = p.days.find((d) => d.date === opened?.date);
            return day ? [{ ...p, day }] : [];
          })}
          columns={[
            { title: "Guard", dataIndex: "name" },
            { title: "Type", render: (_, p) => <Tag color={ROLE_COLOR[p.day.role]}>{p.day.role}</Tag> },
            { title: "Shift", render: (_, p) => p.day.shift ?? <Tag>Not on shift</Tag> },
            { title: "In", render: (_, p) => clock(p.day.timeIn) },
            { title: "Out", render: (_, p) => clock(p.day.timeOut) },
          ]}
        />
      </Drawer>
    </>
  );
}
