"use client";

import { DeleteOutlined, EditOutlined, PlusOutlined, SearchOutlined, SwapOutlined } from "@ant-design/icons";
import { App, Button, Card, Empty, Input, Popconfirm, Select, Space, Tag } from "antd";
import dayjs from "dayjs";
import { useMemo, useState } from "react";
import { FitTable } from "@/components/fit-table";
import { PageHeader } from "@/components/page-header";
import { P, can } from "@/lib/permissions";
import { usePosting, usePostingAction } from "@/lib/posting-queries";
import type { PostingPerson, PostingPost, SessionUser } from "@/lib/types";
import { PlaceModal, PostModal } from "./posting-modals";

type Editing =
  | { kind: "post"; propertyId: string; post: PostingPost | null }
  | { kind: "place"; ids: string[] };

/** Which guards the table lists. */
const ALL = "all";
const NO_POST = "no-post";
const atProperty = (id: string) => `property:${id}`;
const atPost = (id: string) => `post:${id}`;

function isAt(person: PostingPerson, where: string) {
  if (where === ALL) return true;
  if (where === NO_POST) return !person.postId;
  return where === atProperty(person.propertyId ?? "") || where === atPost(person.postId ?? "");
}

const day = (date: string) => dayjs(date).format("MMM D, YYYY");

export function PostingView({ me }: { me: SessionUser }) {
  const { message } = App.useApp();
  const manage = can(me, P.postingManage);
  const posting = usePosting();
  const action = usePostingAction();
  const [editing, setEditing] = useState<Editing>();
  const [selected, setSelected] = useState<string[]>([]);
  const [term, setTerm] = useState("");
  const [where, setWhere] = useState(ALL);

  const properties = useMemo(() => posting.data?.properties ?? [], [posting.data]);
  const people = useMemo(() => posting.data?.people ?? [], [posting.data]);
  const propertyNames = useMemo(() => new Map(properties.map((p) => [p.id, p.name])), [properties]);
  const postNames = useMemo(() => new Map(properties.flatMap((p) => p.posts.map((x) => [x.id, `${x.code} - ${x.name}`] as const))), [properties]);
  const shown = people.filter((p) => isAt(p, where) && `${p.name} ${p.employeeNo}`.toLowerCase().includes(term.trim().toLowerCase()));
  const count = (at: string) => people.filter((p) => isAt(p, at)).length;
  const toggle = (at: string) => setWhere((current) => (current === at ? ALL : at));
  const whereOptions = [
    { value: ALL, label: `All guards (${people.length})` },
    { value: NO_POST, label: `No post location (${count(NO_POST)})` },
    ...properties.map((property) => ({
      label: property.name,
      title: property.name,
      options: [
        { value: atProperty(property.id), label: `All of ${property.name} (${count(atProperty(property.id))})` },
        ...property.posts.map((post) => ({ value: atPost(post.id), label: `${post.code} - ${post.name} (${count(atPost(post.id))})` })),
      ],
    })),
  ];
  const close = () => setEditing(undefined);

  async function remove(path: string) {
    try {
      await action.mutateAsync({ path, method: "DELETE" });
      setWhere(ALL); // what was filtered on may be the thing just deleted
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  }

  const removeButton = (title: string, path: string) => (
    <Popconfirm title={title} onConfirm={() => remove(path)}>
      <Button size="small" type="text" danger icon={<DeleteOutlined />} aria-label={title} />
    </Popconfirm>
  );

  return (
    <div className="flex flex-col gap-4">
      <div className="cp-card p-4 sm:p-6">
        <PageHeader
          title="Properties & posts"
          description="Select a post location to list its guards. To move guards, tick them in the list and assign. Properties are added and edited in Client Admin."
        />
        {!posting.isLoading && properties.length === 0 ? <Empty description="No properties yet. Add them in Client Admin, under Properties." /> : null}
        <div className={`grid grid-cols-1 gap-3 ${properties.length > 1 ? "xl:grid-cols-2" : ""}`}>
          {properties.map((property) => (
            <Card
              key={property.id}
              size="small"
              title={
                <>
                  {property.name} ({property.code}) {property.retired ? <Tag>Retired</Tag> : null}
                </>
              }
              extra={
                manage && !property.retired ? (
                  <Button size="small" icon={<PlusOutlined />} onClick={() => setEditing({ kind: "post", propertyId: property.id, post: null })}>
                    Add post location
                  </Button>
                ) : null
              }
            >
              {property.posts.length === 0 ? <div className="text-sm text-gray-500">No post locations yet.</div> : null}
              <div className="flex flex-col divide-y divide-gray-500/15">
                {property.posts.map((post) => (
                  <div key={post.id} className="flex items-center gap-2 py-1">
                    <button
                      type="button"
                      aria-pressed={where === atPost(post.id)}
                      onClick={() => toggle(atPost(post.id))}
                      className={`flex min-w-0 flex-1 cursor-pointer items-center justify-between gap-3 rounded-lg px-2 py-1 text-left hover:bg-gray-500/10 ${where === atPost(post.id) ? "bg-gray-500/15" : ""}`}
                    >
                      <span>
                        <span className="block font-medium">
                          {post.code} - {post.name} {post.armed ? <Tag color="red">Armed</Tag> : null}
                        </span>
                        <span className="block text-xs text-gray-500">{post.position}</span>
                      </span>
                      <span className="text-sm whitespace-nowrap">
                        {count(atPost(post.id))} {count(atPost(post.id)) === 1 ? "guard" : "guards"}
                      </span>
                    </button>
                    {manage ? (
                      <Space>
                        <Button size="small" type="text" icon={<EditOutlined />} aria-label="Edit post location" onClick={() => setEditing({ kind: "post", propertyId: property.id, post })} />
                        {removeButton("Delete this post location?", `posts/${post.id}`)}
                      </Space>
                    ) : null}
                  </div>
                ))}
              </div>
            </Card>
          ))}
        </div>
      </div>

      <div className="cp-card p-4 sm:p-6">
        <div className="mb-3 flex flex-wrap items-center gap-2">
          <Input allowClear className="max-w-xs" prefix={<SearchOutlined />} placeholder="Search guard" value={term} onChange={(e) => setTerm(e.target.value)} />
          <Select className="w-full sm:w-72" aria-label="Filter by location" value={where} onChange={setWhere} options={whereOptions} popupMatchSelectWidth={false} />
          {manage ? (
            <Space className="ml-auto">
              {selected.length > 0 ? (
                <Button type="link" onClick={() => setSelected([])}>
                  Clear selection
                </Button>
              ) : null}
              <Button type="primary" icon={<SwapOutlined />} disabled={selected.length === 0 || properties.every((p) => p.retired)} onClick={() => setEditing({ kind: "place", ids: selected })}>
                {selected.length > 0 ? `Assign ${selected.length} selected` : "Assign selected"}
              </Button>
            </Space>
          ) : null}
        </div>
        <FitTable<PostingPerson>
          rowKey="deploymentId"
          size="small"
          loading={posting.isLoading}
          dataSource={shown}
          rowSelection={manage ? { selectedRowKeys: selected, preserveSelectedRowKeys: true, onChange: (keys) => setSelected(keys as string[]) } : undefined}
          pagination={{ pageSize: 20, hideOnSinglePage: true }}
          locale={{ emptyText: <Empty description={people.length > 0 ? "No guards match." : "No guards deployed to you."} /> }}
          columns={[
            {
              title: "Guard",
              sorter: (a, b) => a.name.localeCompare(b.name),
              render: (_, p) => (
                <div>
                  <div className="font-medium">{p.name}</div>
                  <div className="text-xs text-gray-500">{p.employeeNo}</div>
                </div>
              ),
            },
            { title: "Role", dataIndex: "role" },
            {
              title: "Assigned to",
              render: (_, p) =>
                p.propertyId ? (
                  <div>
                    <div>{p.postId ? postNames.get(p.postId) : <Tag color="orange">No post location</Tag>}</div>
                    <div className="text-xs text-gray-500">{propertyNames.get(p.propertyId)}</div>
                  </div>
                ) : (
                  <Tag color="orange">Not assigned</Tag>
                ),
            },
            { title: "Deployed", render: (_, p) => (p.endDate ? `${day(p.startDate)} – ${day(p.endDate)}` : `Since ${day(p.startDate)}`) },
          ]}
        />
      </div>

      {editing?.kind === "post" ? <PostModal propertyId={editing.propertyId} post={editing.post} onClose={close} /> : null}
      {editing?.kind === "place" ? (
        <PlaceModal
          ids={editing.ids}
          properties={properties.filter((p) => !p.retired)}
          onClose={close}
          onPlaced={() => {
            setSelected([]);
            close();
          }}
        />
      ) : null}
    </div>
  );
}
