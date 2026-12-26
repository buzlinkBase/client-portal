"use client";

import { ArrowLeftOutlined, LeftOutlined, RightOutlined } from "@ant-design/icons";
import { Alert, Button, Drawer, Empty, Spin } from "antd";
import dayjs from "dayjs";
import { ConcernForm } from "@/components/concerns/concern-form";
import { ConcernThread } from "@/components/concerns/concern-thread";
import { useConcerns, useDtr } from "@/lib/queries";
import type { DayTarget } from "@/lib/types";
import { DayByShift } from "./day-by-shift";
import { GuardDay } from "./guard-day";

/** The most rows the API gives at once; a client with more guards on one day is told to search. */
const MAX_ROWS = 200;

interface DayDrawerProps {
  target: DayTarget | null;
  /** The range the page shows; previous and next stay inside it. */
  from: string;
  to: string;
  siteId?: string;
  periodId?: string;
  canReview: boolean;
  onOpen: (target: DayTarget) => void;
  onClose: () => void;
}

/** One day of the time logs: everyone's by shift, or one guard's with the punches, and the concerns raised about it. */
export function DayDrawer({ target, ...props }: DayDrawerProps) {
  const { from, to, onOpen, onClose } = props;
  const day = target?.day;
  const step = (days: number) => dayjs(day).add(days, "day").format("YYYY-MM-DD");
  const move = (days: number) => target && onOpen({ ...target, day: step(days) });

  return (
    <Drawer
      open={!!target}
      onClose={onClose}
      size="min(100vw, 40rem)"
      destroyOnHidden
      title={day ? dayjs(day).format("dddd, MMM D, YYYY") : ""}
      extra={
        day ? (
          <div className="flex gap-1">
            <Button type="text" aria-label="Previous day" icon={<LeftOutlined />} disabled={day <= from} onClick={() => move(-1)} />
            <Button type="text" aria-label="Next day" icon={<RightOutlined />} disabled={day >= to} onClick={() => move(1)} />
          </div>
        ) : null
      }
    >
      {target ? <DayContent key={`${target.day}|${target.person ?? ""}`} {...props} target={target} /> : null}
    </Drawer>
  );
}

function DayContent({ target, siteId, periodId, canReview, onOpen }: DayDrawerProps & { target: DayTarget }) {
  const { day, person } = target;
  const logs = useDtr({ from: day, to: day, siteId, periodId, guardId: person, page: 1, pageSize: MAX_ROWS });
  const concerns = useConcerns({ from: day, to: day, periodId, guardId: person });

  if (logs.isError) return <Alert type="error" showIcon title={logs.error instanceof Error ? logs.error.message : "The day could not be loaded."} />;
  // Another day's rows are kept while the next loads elsewhere; here they would be shown under the wrong date.
  if (logs.isLoading || logs.isPlaceholderData) return <Spin className="my-12 w-full" />;

  const rows = logs.data?.rows ?? [];
  const threads = concerns.data ?? [];
  const posted = rows.filter((r) => r.isFinal);
  const signedOff = posted.length > 0 && posted.every((r) => r.status === "SignedOff");
  const guardName = rows[0]?.guardName ?? threads[0]?.guardName ?? "this guard";

  return (
    <div className="flex flex-col gap-5">
      {person ? (
        <Button type="link" className="self-start p-0!" icon={<ArrowLeftOutlined />} onClick={() => onOpen({ day })}>
          Everyone on this day
        </Button>
      ) : null}

      {rows.length === 0 ? (
        <Empty description={person ? "No time log for this guard on this day." : "No time logs on this day."} />
      ) : person ? (
        <GuardDay rows={rows} />
      ) : (
        <DayByShift rows={rows} total={logs.data?.total ?? 0} onPick={(guardId) => onOpen({ day, person: guardId })} />
      )}

      <section aria-label="Concerns" className="flex flex-col gap-3">
        <h3 className="m-0 text-sm font-semibold">Concerns{threads.length > 0 ? ` (${threads.length})` : ""}</h3>
        {concerns.isError ? <Alert type="error" showIcon title="The concerns could not be loaded." /> : null}
        {threads.map((c) => (
          <ConcernThread key={c.id} concern={c} canReview={canReview} />
        ))}
        {concerns.isSuccess && threads.length === 0 ? <p className="m-0 text-sm text-gray-500">None raised.</p> : null}
        {signedOff ? (
          <p className="m-0 text-xs text-gray-500">This day is signed off. To question it now, dispute the bill under Bills &amp; payments.</p>
        ) : posted.length === 0 && rows.length > 0 ? (
          <p className="m-0 text-xs text-gray-500">You can raise a concern once your agency posts this day.</p>
        ) : canReview && posted.length > 0 ? (
          <div>
            <ConcernForm day={day} guardId={person} periodId={periodId} about={person ? guardName : "the whole day"} />
            {person ? null : <p className="mt-2 mb-0 text-xs text-gray-500">For one guard, select the guard first.</p>}
          </div>
        ) : null}
      </section>
    </div>
  );
}
