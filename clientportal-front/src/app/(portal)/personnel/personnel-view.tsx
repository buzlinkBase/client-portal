"use client";

import { ReloadOutlined, SearchOutlined } from "@ant-design/icons";
import dayjs from "dayjs";
import Link from "next/link";
import { guardLink } from "../analytics/analytics-shared";
import { PageHeader } from "@/components/page-header";
import { BarList } from "@/components/bar-list";
import { Button, Card, Empty, Input, Select, Table, Tag } from "antd";
import { useMemo } from "react";
import { usePersonnel, useSites } from "@/lib/queries";
import type { DeployedPost } from "@/lib/types";
import { useUrlFilters } from "@/lib/use-url-filters";

const DEFAULTS = { q: "", site: "", role: "" };

/** The last 30 days, the range a person's record opens on. */
const recent = () => ({ from: dayjs().subtract(29, "day").format("YYYY-MM-DD"), to: dayjs().format("YYYY-MM-DD") });

const ROLE_COLOR = { Regular: "blue", Reliever: "gold", Augmentation: "purple" } as const;

const matches = (post: DeployedPost, term: string) =>
  `${post.code} ${post.name} ${post.people.map((p) => `${p.name} ${p.employeeNo}`).join(" ")}`.toLowerCase().includes(term);

export function PersonnelView() {
  const { values, set, clear, active } = useUrlFilters(DEFAULTS);
  const personnel = usePersonnel(values.site || undefined);
  const sites = useSites();
  const data = personnel.data;

  const shown = useMemo(() => {
    const term = values.q.trim().toLowerCase();
    const narrowed = !!term || !!values.role;
    return (data?.sites ?? [])
      .map((s) => ({
        ...s,
        posts: s.posts
          .map((p) => (values.role ? { ...p, people: p.people.filter((x) => x.role === values.role) } : p))
          .filter((p) => (!values.role || p.people.length > 0) && (!term || matches(p, term))),
      }))
      .filter((s) => !narrowed || s.posts.length > 0);
  }, [data, values.q, values.role]);

  return (
    <div className="flex flex-col gap-4">
      <div className="cp-card p-4 sm:p-6">
        <PageHeader
          title="Deployed personnel"
          description={<>Who is assigned to each of your post locations today.</>}
          actions={
            <>
              <Button icon={<ReloadOutlined />} loading={personnel.isFetching} onClick={() => void personnel.refetch()}>
                Refresh
              </Button>
            </>
          }
        />
        <div className="flex flex-wrap items-center gap-2">
          <Input
            allowClear
            className="max-w-xs"
            prefix={<SearchOutlined />}
            placeholder="Search post location or name"
            value={values.q}
            onChange={(e) => set({ q: e.target.value })}
          />
          <Select
            className="w-60"
            aria-label="Property"
            value={values.site}
            onChange={(site) => set({ site })}
            options={[{ value: "", label: "All properties" }, ...(sites.data ?? []).map((s) => ({ value: s.id, label: s.name }))]}
          />
          <Select
            className="w-52"
            aria-label="Deployment type"
            value={values.role}
            onChange={(role) => set({ role })}
            options={[{ value: "", label: "All deployment types" }, ...Object.keys(ROLE_COLOR).map((r) => ({ value: r, label: r }))]}
          />
          <Button disabled={!active} onClick={clear}>
            Clear filters
          </Button>
          <span className="ml-auto text-sm text-gray-600">
            <strong>{data?.deployed ?? 0}</strong> deployed
          </span>
        </div>
      </div>

      {shown.some((s) => s.posts.some((p) => p.people.length > 0)) ? (
        <Card title="People per post location">
          <BarList
            label="People deployed per post location today"
            rows={shown.flatMap((s) =>
              s.posts
                .filter((p) => p.people.length > 0)
                .map((p) => ({
                  key: `${s.siteId}|${p.postId}`,
                  label: `${p.name} · ${s.name}`,
                  segments: [{ value: p.people.length, fill: "fill-emerald-500" }],
                })),
            )}
          />
        </Card>
      ) : null}

      {shown.map((site) => (
        <Card key={site.siteId} title={site.name}>
          <Table<DeployedPost>
            rowKey="postId"
            size="small"
            pagination={false}
            scroll={{ x: "max-content" }}
            dataSource={site.posts}
            locale={{ emptyText: "No post locations at this property yet." }}
            expandable={{
              rowExpandable: (p) => p.people.length > 0,
              expandedRowRender: (p) => (
                <ul className="m-0 flex list-none flex-col gap-1 p-0">
                  {p.people.map((person) => (
                    <li key={person.guardId} className="flex flex-wrap items-center gap-2">
                      <Link href={guardLink(person.guardId, recent())}>{person.name}</Link>
                      <span className="text-xs text-gray-500">{person.employeeNo}</span>
                      <Tag color={ROLE_COLOR[person.role]}>{person.role}</Tag>
                    </li>
                  ))}
                </ul>
              ),
            }}
            columns={[
              { title: "Post location", render: (_, p) => p.name },
              { title: "Position", dataIndex: "position" },
              { title: "People", align: "right", render: (_, p) => p.people.length },
            ]}
          />
        </Card>
      ))}

      {!personnel.isLoading && shown.length === 0 ? (
        <div className="cp-card p-6">
          <Empty description={personnel.isError ? "Could not load your personnel. Select Refresh to try again." : active ? "Nothing matches these filters." : "No post locations are set up yet."} />
        </div>
      ) : null}
    </div>
  );
}
