"use client";

import { HistoryOutlined } from "@ant-design/icons";
import { Alert, Button, Popover } from "antd";
import dayjs from "dayjs";
import { dateSpan } from "@/lib/date-span";
import { usePosting } from "@/lib/queries";

const DATE = "YYYY-MM-DD";

/**
 * Tells the client which days in the range are not final yet. Attendance is final only once the agency posts it: until then schedules and
 * adjustments may still change the hours, lateness and even which site a day is filed at. Shows nothing when the whole range is posted.
 */
export function PostingNotice({
  from,
  to,
  className,
  onShowPosted,
}: {
  from: string;
  to: string;
  className?: string;
  /** Moves the page to the latest posted days. Offered only when nothing in the range is posted. */
  onShowPosted?: (postedThrough: string) => void;
}) {
  const data = usePosting({ from, to }).data;
  if (!data) return null;

  const through = data.postedThrough;
  const endsUnposted = !through || dayjs(to).isAfter(through, "day");
  if (!endsUnposted && data.unpostedRecords === 0) return null;

  const nonePosted = !through || dayjs(from).isAfter(through, "day");
  const start = nonePosted ? from : dayjs(through).add(1, "day").format(DATE);
  const title = endsUnposted ? `${dateSpan(start, to)}: not final yet` : "Some of these days are not final yet";

  const more = (
    <div className="flex max-w-xs flex-col gap-2 text-sm">
      <div>Until a day is posted, schedule changes and corrections can still change its hours, lateness and property.</div>
      {data.unpostedRecords > 0 ? (
        <div>
          Daily records waiting to be posted: {data.unpostedRecords}.
        </div>
      ) : null}
      {data.latestPunch && (!through || dayjs(data.latestPunch).isAfter(through, "day")) ? (
        <div>Clock-ins received up to {dayjs(data.latestPunch).format("MMM D, YYYY")}. See today&apos;s on the Overview.</div>
      ) : null}
    </div>
  );

  return (
    <Alert
      className={className}
      type="info"
      showIcon
      title={
        <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
          <div>
            <span className="font-semibold">{title}</span>
            <span className="block text-sm">
              Your agency still has to post these time logs.{through ? ` Latest posted day: ${dayjs(through).format("MMM D, YYYY")}.` : ""}{" "}
              <Popover content={more} trigger="click">
                <Button type="link" size="small" className="h-auto! p-0!">
                  Learn more
                </Button>
              </Popover>
            </span>
          </div>
          {onShowPosted && nonePosted && through ? (
            <Button type="primary" icon={<HistoryOutlined />} onClick={() => onShowPosted(through)}>
              Show latest posted days
            </Button>
          ) : null}
        </div>
      }
    />
  );
}
