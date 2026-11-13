"use client";

import { SearchOutlined } from "@ant-design/icons";
import { App, Button, Empty, Input, Radio, Rate, Segmented, Select } from "antd";
import { useMemo, useState } from "react";
import { useGuardRows, useMyRatings, useSites, useSubmitRating } from "@/lib/queries";
import { useUrlFilters } from "@/lib/use-url-filters";

const FILTER_DEFAULTS = { q: "", kind: "all" };

export function RatingsView() {
  const { message } = App.useApp();
  const sites = useSites();
  const guards = useGuardRows();
  const mine = useMyRatings();
  const submit = useSubmitRating();

  const [kind, setKind] = useState<"site" | "guard">("site");
  const [target, setTarget] = useState<string | undefined>();
  const [stars, setStars] = useState(0);
  const [comment, setComment] = useState("");

  const options = useMemo(
    () =>
      kind === "site"
        ? (sites.data ?? []).map((s) => ({ value: s.id, label: s.name }))
        : (guards.data ?? []).map((g) => ({ value: g.guardId, label: g.name })),
    [kind, sites.data, guards.data],
  );

  const { values, set, clear, active } = useUrlFilters(FILTER_DEFAULTS);
  const myRatings = useMemo(() => {
    const term = values.q.trim().toLowerCase();
    return (mine.data ?? []).filter(
      (r) =>
        (values.kind === "all" || (values.kind === "site" ? !!r.siteId : !!r.guardId)) &&
        (!term || `${r.targetName} ${r.comment ?? ""}`.toLowerCase().includes(term)),
    );
  }, [mine.data, values.q, values.kind]);

  async function send() {
    if (!target || stars < 1) return;
    try {
      await submit.mutateAsync({
        siteId: kind === "site" ? target : null,
        guardId: kind === "guard" ? target : null,
        stars,
        comment: comment.trim() || null,
      });
      message.success("Thank you for your feedback.");
      setTarget(undefined);
      setStars(0);
      setComment("");
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  }

  return (
    <div className="flex flex-col gap-4">
      <div className="rounded-xl bg-white p-4 sm:p-6">
        <h1 className="m-0 mb-1 text-xl font-semibold">Rate our service</h1>
        <p className="mt-0 mb-4 text-sm text-gray-500">Rate a site or a guard from 1 to 5 stars. Rating again this month replaces your earlier rating.</p>
        <div className="flex max-w-xl flex-col gap-3">
          <Radio.Group
            value={kind}
            onChange={(e) => {
              setKind(e.target.value);
              setTarget(undefined);
            }}
            options={[
              { value: "site", label: "A site" },
              { value: "guard", label: "A guard" },
            ]}
          />
          <Select showSearch optionFilterProp="label" placeholder={kind === "site" ? "Choose a site" : "Choose a guard"} value={target} options={options} onChange={setTarget} />
          <Rate value={stars} onChange={setStars} />
          <Input.TextArea rows={3} maxLength={1000} placeholder="Comments (optional)" value={comment} onChange={(e) => setComment(e.target.value)} />
          <Button type="primary" className="self-start" disabled={!target || stars < 1} loading={submit.isPending} onClick={send}>
            Send rating
          </Button>
        </div>
      </div>

      {(mine.data?.length ?? 0) > 0 ? (
        <div className="rounded-xl bg-white p-4 sm:p-6">
          <h2 className="mt-0 mb-3 text-base font-semibold">Your ratings this month</h2>
          <div className="mb-3 flex flex-wrap items-center gap-2">
            <Input
              allowClear
              className="max-w-xs"
              prefix={<SearchOutlined />}
              placeholder="Search by name or comment"
              value={values.q}
              onChange={(e) => set({ q: e.target.value })}
            />
            <Segmented
              value={values.kind}
              onChange={(next) => set({ kind: String(next) })}
              options={[
                { value: "all", label: "All" },
                { value: "site", label: "Sites" },
                { value: "guard", label: "Guards" },
              ]}
            />
            <Button disabled={!active} onClick={clear}>
              Clear filters
            </Button>
          </div>
          <div className="flex flex-col gap-2">
            {myRatings.length === 0 ? (
              <Empty description="No ratings match these filters.">
                <Button onClick={clear}>Clear filters</Button>
              </Empty>
            ) : null}
            {myRatings.map((r) => (
              <div key={r.id} className="flex flex-wrap items-center gap-2 text-sm">
                <b>{r.targetName}</b>
                <Rate disabled value={r.stars} className="text-sm" />
                {r.comment ? <span className="text-gray-500">{r.comment}</span> : null}
              </div>
            ))}
          </div>
        </div>
      ) : null}
    </div>
  );
}
