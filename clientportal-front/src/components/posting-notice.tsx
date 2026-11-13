"use client";

import { Alert } from "antd";
import dayjs from "dayjs";
import { usePosting } from "@/lib/queries";

const day = (value: string) => dayjs(value).format("MMM D, YYYY");

/**
 * Tells the client which days in the range are not final yet. Attendance is final only once the agency posts it: until then schedules and
 * adjustments may still change the hours, lateness and even which site a day is filed at. Shows nothing when the whole range is posted.
 */
export function PostingNotice({ from, to, className }: { from: string; to: string; className?: string }) {
  const posting = usePosting({ from, to });
  const data = posting.data;
  if (!data) return null;

  const through = data.postedThrough;
  if (through && !dayjs(to).isAfter(through, "day") && data.unpostedRecords === 0) return null;

  const start = through && dayjs(through).isAfter(dayjs(from).subtract(1, "day"), "day") ? dayjs(through).add(1, "day").format("YYYY-MM-DD") : from;
  const title = !through
    ? "These time logs are not final yet."
    : dayjs(to).isAfter(through, "day")
      ? `Final up to ${day(through)}. ${day(start)} – ${day(to)} is not posted yet.`
      : "Some days in this range are not posted yet.";

  const details = [
    "Attendance becomes final once your agency posts the time logs. Until then, schedules and adjustments may still change hours, lateness and where a day is filed.",
    data.unpostedRecords > 0 ? `${data.unpostedRecords} day record${data.unpostedRecords === 1 ? " is" : "s are"} being prepared.` : null,
    data.latestPunch && (!through || dayjs(data.latestPunch).isAfter(through, "day"))
      ? `Punches up to ${day(data.latestPunch)} are in; they show here once posted and on the Overview as they happen.`
      : null,
  ].filter(Boolean);

  return <Alert className={className} type="info" showIcon title={title} description={details.join(" ")} />;
}
