"use client";

import { App, Button, Input, Radio, Rate, Select } from "antd";
import { useMemo, useState } from "react";
import { useGuardRows, useMyRatings, useSites, useSubmitRating } from "@/lib/queries";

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
          <div className="flex flex-col gap-2">
            {mine.data?.map((r) => (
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
