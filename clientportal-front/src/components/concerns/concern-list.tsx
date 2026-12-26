"use client";

import { Alert, Empty, Segmented, Spin } from "antd";
import { useState } from "react";
import { useConcerns } from "@/lib/queries";
import type { Concern, DayTarget } from "@/lib/types";
import { ConcernThread } from "./concern-thread";

type Show = "open" | "closed";

/** Every concern in a verified period, open ones first to work through before signing off. */
export function ConcernList({ periodId, canReview, onOpen }: { periodId: string; canReview: boolean; onOpen: (target: DayTarget) => void }) {
  const concerns = useConcerns({ periodId });
  const [picked, setPicked] = useState<Show>();

  if (concerns.isError) return <Alert type="error" showIcon title={concerns.error instanceof Error ? concerns.error.message : "The concerns could not be loaded."} />;
  if (concerns.isLoading) return <Spin className="my-8 w-full" />;

  const all = concerns.data ?? [];
  const open = all.filter((c) => !c.resolved);
  const closed = all.filter((c) => c.resolved);
  if (all.length === 0) return <Empty description="No concerns. Select a day under Hours per day to raise one." />;

  const show = picked ?? (open.length > 0 ? "open" : "closed");
  const rows: Concern[] = show === "open" ? open : closed;
  return (
    <div className="flex max-w-3xl flex-col gap-3">
      <Segmented<Show>
        className="self-start"
        value={show}
        onChange={setPicked}
        options={[
          { value: "open", label: `Open (${open.length})` },
          { value: "closed", label: `Closed (${closed.length})` },
        ]}
      />
      {rows.length === 0 ? <Empty description={show === "open" ? "Nothing is open." : "Nothing is closed yet."} /> : null}
      {rows.map((c) => (
        <ConcernThread key={c.id} concern={c} canReview={canReview} onOpenDay={() => onOpen({ day: c.workDate, person: c.guardId ?? undefined })} />
      ))}
    </div>
  );
}
