import { InfoCircleOutlined } from "@ant-design/icons";
import { Tooltip } from "antd";
import Link from "next/link";
import type { ReactNode } from "react";

const TILE = "rounded-lg border border-gray-100 bg-gray-50 p-3";
const TILE_LINK = `${TILE} block text-inherit transition-colors hover:border-emerald-300 hover:bg-emerald-50 focus-visible:outline-2 focus-visible:outline-emerald-500`;

/** A tile's box. With `href` it is a link, with `onClick` a button: a figure that opens the records behind it. */
function TileFrame({ href, onClick, label, children }: { href?: string; onClick?: () => void; label: string; children: ReactNode }) {
  if (href)
    return (
      <Link href={href} className={TILE_LINK} aria-label={`${label}: show the records`}>
        {children}
      </Link>
    );
  if (onClick)
    return (
      <button type="button" onClick={onClick} className={`${TILE_LINK} w-full cursor-pointer text-left`} aria-label={`${label}: show the guards`}>
        {children}
      </button>
    );
  return <div className={TILE}>{children}</div>;
}

/** A small figure with a label: the portal's summary tile. `hint` says where the figure comes from (shown on hover or tap of the info icon). */
export function Tile({ label, value, tone, hint, href, onClick }: { label: string; value: string | number; tone?: "warn" | "bad" | "good"; hint?: ReactNode; href?: string; onClick?: () => void }) {
  const color = tone === "bad" ? "text-red-600" : tone === "warn" ? "text-amber-600" : tone === "good" ? "text-emerald-600" : "text-gray-900";
  return (
    <TileFrame href={href} onClick={onClick} label={label}>
      <div className="flex items-center gap-1 text-xs text-gray-500">
        <span>{label}</span>
        {hint ? (
          <Tooltip title={hint} trigger={["hover", "click"]}>
            <InfoCircleOutlined className="cursor-help text-gray-400" aria-label={`How ${label} is worked out`} />
          </Tooltip>
        ) : null}
      </div>
      <div className={`text-2xl font-semibold ${color}`}>{value}</div>
    </TileFrame>
  );
}

/**
 * A figure against the one before it. `goodWhen` says which direction is good news (fewer late days is "down"), so the change is coloured
 * by meaning, not by sign.
 */
export function CompareTile({ label, value, previous, goodWhen, decimals = 0, href }: { label: string; value: number; previous: number; goodWhen: "up" | "down"; decimals?: number; href?: string }) {
  const change = value - previous;
  const good = change === 0 ? null : goodWhen === "up" ? change > 0 : change < 0;
  const tone = good === null ? "text-gray-400" : good ? "text-emerald-600" : "text-red-600";
  const text = change === 0 ? "No change" : `${change > 0 ? "▲" : "▼"} ${Math.abs(change).toFixed(decimals)} vs before`;
  return (
    <TileFrame href={href} label={label}>
      <div className="text-xs text-gray-500">{label}</div>
      <div className="text-2xl font-semibold text-gray-900">{value.toFixed(decimals)}</div>
      <div className={`text-xs ${tone}`}>{text}</div>
    </TileFrame>
  );
}

/** A rate (0–1) as a whole percent; "—" when there is nothing to show. */
export const pct = (rate: number | null | undefined) => (rate === null || rate === undefined ? "—" : `${Math.round(rate * 100)}%`);

/**
 * A rate against the one before it, in percentage points. Either side may be missing (no shifts, no days worked), then the change is left
 * out rather than guessed.
 */
export function RateTile({ label, rate, previous, goodWhen, href }: { label: string; rate: number | null; previous: number | null; goodWhen: "up" | "down"; href?: string }) {
  const change = rate !== null && previous !== null ? Math.round((rate - previous) * 100) : null;
  const good = change === null || change === 0 ? null : goodWhen === "up" ? change > 0 : change < 0;
  const tone = good === null ? "text-gray-400" : good ? "text-emerald-600" : "text-red-600";
  const text = change === null ? "No earlier figure" : change === 0 ? "No change" : `${change > 0 ? "▲" : "▼"} ${Math.abs(change)} pts vs before`;
  return (
    <TileFrame href={href} label={label}>
      <div className="text-xs text-gray-500">{label}</div>
      <div className="text-2xl font-semibold text-gray-900">{pct(rate)}</div>
      <div className={`text-xs ${tone}`}>{text}</div>
    </TileFrame>
  );
}

/** A white section with a title and optional controls on the right. */
export function Card({ title, extra, children }: { title: string; extra?: ReactNode; children: ReactNode }) {
  return (
    <section className="rounded-xl bg-white p-4 sm:p-6">
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <h2 className="m-0 mr-auto text-base font-semibold">{title}</h2>
        {extra}
      </div>
      {children}
    </section>
  );
}
