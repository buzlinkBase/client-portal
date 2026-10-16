"use client";

import { DatePicker, Grid } from "antd";
import type { Dayjs } from "dayjs";
import { useState } from "react";
import { pickRange, rangeKey, shownRange, type DateRange, type RangeDraft } from "@/lib/range-draft";

type Range = [Dayjs, Dayjs];

interface MobileRangePickerProps {
  value?: DateRange | null;
  /** Called with a complete range (or null when cleared), like antd's RangePicker. */
  onChange?: (value: Range | null, dateStrings: [string, string]) => void;
  allowClear?: boolean;
  disabledDate?: (date: Dayjs) => boolean;
  className?: string;
}

const FORMAT = "YYYY-MM-DD";

/**
 * A date-range field that works on a phone. antd's RangePicker opens two months side by side, which is wider than a phone screen, so below the
 * `md` breakpoint this shows two stacked single-date pickers (Start, End) instead and gives the same answer: a complete range or nothing. Picking
 * only one end is held until the other is chosen. Use it for every range in the portal, never antd's RangePicker directly.
 */
export function MobileRangePicker({ value, onChange, allowClear = true, disabledDate, className }: MobileRangePickerProps) {
  const screens = Grid.useBreakpoint();
  const [draft, setDraft] = useState<RangeDraft | null>(null);

  // Before the screen size is known (the server render) the normal picker is used; a phone switches as soon as the page loads.
  if (screens.md !== false) {
    return (
      <DatePicker.RangePicker
        value={value as Parameters<typeof DatePicker.RangePicker>[0]["value"]}
        allowClear={allowClear}
        disabledDate={disabledDate}
        className={className}
        onChange={(dates, strings) => onChange?.(dates?.[0] && dates[1] ? [dates[0], dates[1]] : null, strings)}
      />
    );
  }

  const current: DateRange | null = value ? [value[0] ?? null, value[1] ?? null] : null;
  const [from, to] = shownRange(current, draft);

  const emit = (newFrom: Dayjs | null, newTo: Dayjs | null) => {
    const pick = pickRange([newFrom, newTo]);
    if (pick.kind === "draft") {
      setDraft({ range: pick.range, basis: rangeKey(current) });
      return;
    }
    setDraft(null);
    onChange?.(pick.range as Range | null, [newFrom ? newFrom.format(FORMAT) : "", newTo ? newTo.format(FORMAT) : ""]);
  };

  return (
    <div className={`flex w-full flex-col gap-2 ${className ?? ""}`}>
      <DatePicker
        className="w-full"
        allowClear={allowClear}
        placeholder="Start date"
        value={from}
        disabledDate={(d) => (disabledDate?.(d) ?? false) || (to ? d.isAfter(to, "day") : false)}
        onChange={(d) => emit(d ?? null, to ?? null)}
      />
      <DatePicker
        className="w-full"
        allowClear={allowClear}
        placeholder="End date"
        value={to}
        disabledDate={(d) => (disabledDate?.(d) ?? false) || (from ? d.isBefore(from, "day") : false)}
        onChange={(d) => emit(from ?? null, d ?? null)}
      />
    </div>
  );
}
