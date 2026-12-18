"use client";

import { LogoutOutlined, PushpinFilled } from "@ant-design/icons";
import { Button, Menu, Tooltip, type MenuProps } from "antd";
import Link from "next/link";
import type { ReactNode } from "react";
import { BrandMark } from "@/components/brand-mark";
import type { NavPage, NavSection } from "@/lib/navigation";
import type { BrandingView, SessionUser } from "@/lib/types";

/** "Ana Dela Cruz" -> "AD"; falls back to the first letter of whatever there is. */
export function initialsOf(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean);
  if (words.length === 0) return "?";
  return (words.length === 1 ? words[0].slice(0, 2) : words[0][0] + words[words.length - 1][0]).toUpperCase();
}

/** The agency's badge, as in the HRIS side menu: its short name, else the initials of the first two words of its name. */
function agencyBadge({ name, shortName }: BrandingView): string {
  const initials = name.trim().split(/\\s+/).slice(0, 2).map((w) => w[0]?.toUpperCase() ?? "").join("");
  return shortName || initials;
}

/** Smaller text for a longer short name, so it still fits the badge. */
const BADGE_TEXT: Record<number, string> = { 3: "text-sm", 4: "text-xs" };

interface SidebarProps {
  sections: NavSection[];
  pinned: NavPage[];
  selected: string;
  openKeys: string[];
  onOpenChange: (keys: string[]) => void;
  collapsed?: boolean;
  user: SessionUser;
  branding?: BrandingView | null;
  /** The HRIS link or trial card. */
  extra?: ReactNode;
  onNavigate: () => void;
  onSignOut: () => void;
}

/** The HRIS's sidebar: the company card, the grouped menu, then the person signed in. Used by the sider and the small-screen drawer. */
export function Sidebar({ sections, pinned, selected, openKeys, onOpenChange, collapsed = false, user, branding, extra, onNavigate, onSignOut }: SidebarProps) {
  type Item = NonNullable<MenuProps["items"]>[number];
  const item = (page: NavPage, prefix = ""): Item => ({
    key: `${prefix}${page.path}`,
    icon: page.icon,
    label: (
      <Link href={page.path} onClick={onNavigate}>
        {page.label}
      </Link>
    ),
  });

  const items: Item[] = [
    ...(pinned.length > 0
      ? [
          {
            key: "pinned",
            type: "group" as const,
            label: collapsed ? <PushpinFilled aria-label="Pinned" /> : "Pinned",
            children: pinned.map((p) => item(p, "pinned:")),
          },
          { key: "pinned-end", type: "divider" as const },
        ]
      : []),
    // A group with a single page is just that page.
    ...sections.flatMap((s): Item[] =>
      s.title === null || s.pages.length === 1 ? s.pages.map((p) => item(p)) : [{ key: s.key, icon: s.icon, label: s.title, children: s.pages.map((p) => item(p)) }],
    ),
  ];

  const name = branding?.name ?? "Client Portal";
  const badge = branding ? agencyBadge(branding) : null;

  return (
    <div className="flex h-full min-h-0 flex-col">
      <Link href="/" onClick={onNavigate} aria-label="Go to overview" className="brand-chip m-3 flex items-center gap-2.5 rounded-xl px-3 py-2.5 text-white! no-underline shadow-sm">
        {badge ? (
          <span title={name} className={`flex h-8 min-w-8 shrink-0 items-center justify-center rounded-lg border border-white/30 bg-white/20 px-1 font-semibold ${BADGE_TEXT[badge.length] ?? "text-base"}`}>
            {badge}
          </span>
        ) : (
          <BrandMark className="size-8 shrink-0" />
        )}
        {collapsed ? null : (
          <span className="min-w-0 leading-tight">
            <span title={name} className="line-clamp-2 text-sm font-semibold tracking-wide wrap-break-word">
              {name}
            </span>
            <span className="block truncate text-[10px] tracking-[0.16em] text-white/85 uppercase">Client Portal</span>
          </span>
        )}
      </Link>

      <nav aria-label="Main" className="cp-scroll min-h-0 flex-1 overflow-y-auto">
        <Menu
          mode="inline"
          inlineIndent={16}
          className="border-e-0!"
          items={items}
          selectedKeys={[selected, `pinned:${selected}`]}
          {...(collapsed ? {} : { openKeys, onOpenChange })}
        />
      </nav>

      <div className="shrink-0">
        {collapsed ? null : extra}
        <div className="border-t border-gray-100 p-3">
          <div className={collapsed ? "flex flex-col items-center gap-2" : "flex items-center gap-2 rounded-2xl border border-gray-100 p-2"}>
            <Link href="/account" onClick={onNavigate} aria-label="My account" className="side-avatar">
              {initialsOf(user.fullName)}
            </Link>
            {collapsed ? null : (
              <Link href="/account" onClick={onNavigate} className="min-w-0 flex-1 leading-tight text-inherit no-underline">
                <span className="block truncate text-xs font-semibold text-gray-900">{user.fullName}</span>
                <span className="block truncate text-[10px] text-gray-500">My account</span>
              </Link>
            )}
            <Tooltip title="Sign out" placement="right">
              <Button size="small" aria-label="Sign out" icon={<LogoutOutlined />} onClick={onSignOut} />
            </Tooltip>
          </div>
        </div>
      </div>
    </div>
  );
}
