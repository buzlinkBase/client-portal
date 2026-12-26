import dayjs from "dayjs";

/** "Dec 20, 2026", "Dec 20 – 26, 2026", "Nov 28 – Dec 4, 2026" or, across years, both dates in full. */
export function dateSpan(from: string, to: string): string {
  const [start, end] = [dayjs(from), dayjs(to)];
  if (start.isSame(end, "day")) return end.format("MMM D, YYYY");
  if (!start.isSame(end, "year")) return `${start.format("MMM D, YYYY")} – ${end.format("MMM D, YYYY")}`;
  return `${start.format("MMM D")} – ${end.format(start.isSame(end, "month") ? "D, YYYY" : "MMM D, YYYY")}`;
}
