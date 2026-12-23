"use client";

import {
  CloseOutlined,
  ExportOutlined,
  LogoutOutlined,
  MenuFoldOutlined,
  MenuOutlined,
  MenuUnfoldOutlined,
  RocketOutlined,
  SearchOutlined,
  StarFilled,
  StarOutlined,
  UserOutlined,
} from "@ant-design/icons";
import { useQueryClient } from "@tanstack/react-query";
import { App, Avatar, Button, Drawer, Dropdown, Layout, Select, Tooltip } from "antd";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { useEffect, useMemo, useState, type ReactNode } from "react";
import { CommandPalette } from "@/components/nav/command-palette";
import { Sidebar, initialsOf } from "@/components/nav/sidebar";
import { NotificationBell } from "@/components/notification-bell";
import { ThemePicker } from "@/components/theme-picker";
import { HttpError, auth, signInUrl } from "@/lib/http";
import { useLiveConnection } from "@/lib/live";
import { navSections, pageAt } from "@/lib/navigation";
import { LIVE_KEY, NOTIFICATIONS_KEY } from "@/lib/queries";
import type { BrandingView, ClientChoice, SessionUser } from "@/lib/types";
import { useStored } from "@/lib/use-stored";

const { Header, Sider, Content } = Layout;

/** How long after the page opens the trial card stays out of the way, so it doesn't greet people the moment they arrive. */
const TRIAL_CARD_DELAY_MS = 20_000;

/** localStorage flag (suffixed with the person's id): this person already uses the HRIS with a company of their own, so the button says "Go to HRIS". */
const HRIS_COMPANY_KEY = "cp_hris_has_company";

const NONE: string[] = [];
const ALL_GROUPS = ["service", "billing", "comms", "admin"];

export function PortalShell({
  user,
  clients,
  hrisUrl,
  branding,
  children,
}: {
  user: SessionUser;
  clients: ClientChoice[];
  hrisUrl?: string;
  branding?: BrandingView | null;
  children: ReactNode;
}) {
  const pathname = usePathname();
  const { message } = App.useApp();
  const queryClient = useQueryClient();
  const [switching, setSwitching] = useState(false);
  const [navOpen, setNavOpen] = useState(false);
  const [openingHris, setOpeningHris] = useState(false);
  // The HRIS entry starts hidden (so the server and first client render agree) until we know who it is for: someone with no HRIS company of
  // their own yet gets the "Try HRIS" trial card; someone who already has one gets a plain "Go to HRIS" link. That answer is remembered
  // in this browser (per person, so a shared browser doesn't mix people up) so the right one shows at once. Closing the trial card by
  // hand hides it for this visit only.
  const [hrisMode, setHrisMode] = useState<"pending" | "try" | "go">("pending");
  const [trialClosed, setTrialClosed] = useState(false);
  const [trialDue, setTrialDue] = useState(false);
  const hrisCompanyKey = `${HRIS_COMPANY_KEY}:${user.id}`;

  // The trial card shows only after a pause.
  useEffect(() => {
    const timer = setTimeout(() => setTrialDue(true), TRIAL_CARD_DELAY_MS);
    return () => clearTimeout(timer);
  }, []);

  useEffect(() => {
    if (!hrisUrl) return;
    let remembered = false;
    try {
      remembered = localStorage.getItem(hrisCompanyKey) === "1";
    } catch {
      // Storage blocked: just ask.
    }
    let cancelled = false;
    // Set from a callback either way: setting state straight from an effect renders twice.
    (remembered ? Promise.resolve({ hasCompany: true }) : auth<{ hasCompany: boolean }>("hris-status"))
      .then(({ hasCompany }) => {
        if (cancelled) return;
        setHrisMode(hasCompany ? "go" : "try");
        if (!hasCompany) return;
        try {
          localStorage.setItem(hrisCompanyKey, "1");
        } catch {
          // Not remembered: it is asked again next visit.
        }
      })
      // Can't tell: offer the trial rather than nothing.
      .catch(() => !cancelled && setHrisMode("try"));
    return () => {
      cancelled = true;
    };
  }, [hrisUrl, hrisCompanyKey]);

  // The live line: when what this person may do changes (or their client is switched off) the server is asked again. If it now refuses,
  // the session has ended and they are sent to sign in; if only their permissions changed, the page reloads to show them.
  async function revalidate() {
    try {
      const answer = await auth<{ user: SessionUser }>("revalidate", { method: "POST" });
      const same = JSON.stringify([...answer.user.permissions].sort()) === JSON.stringify([...user.permissions].sort());
      // Also when their client was switched off and they were moved to another one: the page must show that client.
      if (!same || answer.user.isClientAdmin !== user.isClientAdmin || answer.user.clientId !== user.clientId) window.location.reload();
    } catch (e) {
      if (e instanceof HttpError && (e.status === 401 || e.status === 403)) window.location.assign(signInUrl(e));
    }
  }

  // Live updates are opt-in (NEXT_PUBLIC_PORTAL_LIVE=1). By default nothing refreshes by itself: people use the Refresh buttons.
  useLiveConnection(
    {
      onAccessChanged: () => void revalidate(),
      onNotification: () => void queryClient.invalidateQueries({ queryKey: NOTIFICATIONS_KEY }),
      onAttendance: () => void queryClient.invalidateQueries({ queryKey: LIVE_KEY }),
    },
    process.env.NEXT_PUBLIC_PORTAL_LIVE === "1",
  );

  // Someone invited to several clients works in one at a time; picking another reloads the page for it.
  async function switchClient(clientId: string) {
    if (clientId === user.clientId) return;
    setSwitching(true);
    try {
      await auth("switch-client", { method: "POST", json: { clientId } });
      window.location.assign("/");
    } catch (e) {
      message.error(e instanceof Error ? e.message : "Could not switch client.");
      setSwitching(false);
    }
  }

  const sections = useMemo(() => navSections(user), [user]);
  // "My account" lives under the person's card, not in the menu, so while it is open no menu row is highlighted.
  const onAccountPage = pathname === "/account" || pathname.startsWith("/account/");
  const current = onAccountPage ? undefined : pageAt(sections, pathname);
  const selected = current?.page.path ?? "";
  const clientName = clients.find((c) => c.id === user.clientId)?.name;

  const [collapsed, setCollapsed] = useStored("cp_nav_collapsed", false);
  const [openKeys, setOpenKeys] = useStored("cp_nav_open", ALL_GROUPS);
  const [pins, setPins] = useStored(`cp_pins:${user.id}`, NONE);
  // A pin to a page this person may no longer open is simply not shown.
  const pinned = pins.flatMap((path) => sections.flatMap((s) => s.pages).filter((p) => p.path === path));
  const isPinned = pins.includes(selected);
  const [searching, setSearching] = useState(false);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") {
        e.preventDefault();
        setSearching(true);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  async function signOut() {
    await auth("logout", { method: "POST" }).catch(() => undefined);
    window.location.assign("/login");
  }

  // Opens the HRIS already signed in: the server hands back an address carrying a one-time code. The tab is opened straight away (a popup
  // blocker only allows it inside the click) and pointed at the address once it arrives; if that fails the sign-in page opens instead.
  async function openHris() {
    if (!hrisUrl) return;
    const tab = window.open("about:blank", "_blank");
    if (tab) tab.opener = null;
    setOpeningHris(true);
    try {
      const { url } = await auth<{ url: string }>("hris-handoff", { method: "POST" });
      if (tab) tab.location.href = url;
      else window.location.assign(url);
    } catch {
      if (tab) tab.location.href = hrisUrl;
      else window.open(hrisUrl, "_blank", "noopener,noreferrer");
    } finally {
      setOpeningHris(false);
    }
  }

  // Bottom of the sidebar. Someone who already has an HRIS company just gets a link; someone who doesn't gets a small, closable invitation.
  const hris =
    !hrisUrl || hrisMode === "pending" ? null : hrisMode === "go" ? (
      <div className="border-t border-gray-100 p-3">
        <Tooltip title="Opens One Punch HRIS, signed in automatically with this account." placement="right">
          <button
            type="button"
            onClick={() => void openHris()}
            disabled={openingHris}
            className="flex w-full cursor-pointer items-center gap-3 rounded-lg border-0 bg-transparent px-3 py-2 text-left text-sm text-gray-600 transition-colors hover:bg-gray-100 hover:text-gray-900 disabled:cursor-wait disabled:opacity-60"
          >
            <RocketOutlined className="text-base" />
            <span className="flex-1">Go to HRIS</span>
            <ExportOutlined className="text-xs text-gray-400" />
          </button>
        </Tooltip>
      </div>
    ) : trialClosed || !trialDue ? null : (
      <div className="m-3 rounded-xl border border-primary/25 bg-primary/10 p-3">
        <div className="mb-1 flex items-start justify-between gap-2">
          <div className="text-sm font-semibold text-gray-900">Try One Punch HRIS</div>
          <button type="button" aria-label="Close" onClick={() => setTrialClosed(true)} className="cursor-pointer border-0 bg-transparent p-0 text-xs text-gray-500 hover:text-gray-700">
            <CloseOutlined />
          </button>
        </div>
        <p className="m-0 mb-3 text-xs text-gray-600">
          Free HR &amp; payroll trial. You&apos;re signed in automatically, or{" "}
          {/* The plain address, with no one-time code: the HRIS asks for their own sign-in. */}
          <a href={hrisUrl} target="_blank" rel="noopener noreferrer" className="font-medium text-primary underline">
            sign in using your credentials
          </a>
          .
        </p>
        <Button block type="primary" icon={<RocketOutlined />} loading={openingHris} onClick={() => void openHris()}>
          Try HRIS
        </Button>
      </div>
    );

  const sidebar = (small: boolean) => (
    <Sidebar
      sections={sections}
      pinned={pinned}
      selected={selected}
      openKeys={openKeys}
      onOpenChange={setOpenKeys}
      collapsed={!small && collapsed}
      user={user}
      branding={branding}
      extra={hris}
      onNavigate={() => setNavOpen(false)}
      onSignOut={() => void signOut()}
    />
  );

  const userMenu = (
    <Dropdown
      trigger={["click"]}
      placement="bottomRight"
      menu={{
        items: [
          {
            key: "who",
            disabled: true,
            label: (
              <div className="py-1">
                <div className="font-medium text-gray-900">{user.fullName}</div>
                <div className="text-xs text-gray-500">{user.email}</div>
                {user.isClientAdmin ? <div className="mt-1 text-[11px] font-semibold tracking-wide text-primary uppercase">Client admin</div> : null}
              </div>
            ),
          },
          { type: "divider" },
          { key: "account", icon: <UserOutlined />, label: <Link href="/account">My account</Link> },
          { key: "out", icon: <LogoutOutlined />, label: "Sign out", onClick: () => void signOut() },
        ],
      }}
    >
      <button type="button" aria-label="Account menu" className="flex cursor-pointer items-center rounded-full border-0 bg-transparent p-1 transition-colors hover:bg-gray-100">
        <Avatar size={32} className="bg-primary/15! font-semibold text-primary!">
          {initialsOf(user.fullName)}
        </Avatar>
      </button>
    </Dropdown>
  );

  return (
    // The whole window is the layout: the sidebar and top bar stay put and the content area fills the height under the bar, however little
    // a page has on it.
    <Layout className="min-h-dvh">
      {/* From the lg breakpoint up the sidebar is always there; below it the same menu opens as a drawer from the top bar's menu button. */}
      <Sider
        theme="light"
        width={252}
        collapsed={collapsed}
        collapsedWidth={88}
        trigger={null}
        className="sticky! top-0 h-dvh! self-start overflow-hidden border-r border-gray-100 max-lg:hidden! [&>.ant-layout-sider-children]:h-full"
      >
        {sidebar(false)}
      </Sider>
      <Drawer placement="left" size={290} open={navOpen} onClose={() => setNavOpen(false)} rootClassName="lg:hidden!" classNames={{ body: "p-0!" }}>
        {sidebar(true)}
      </Drawer>
      <CommandPalette sections={sections} open={searching} onClose={() => setSearching(false)} />
      <Layout className="min-h-dvh min-w-0">
        <Header className="cp-header sticky top-0 z-10 flex items-center justify-between gap-2 border-b border-gray-100 px-3! sm:gap-3 sm:px-6!">
          <div className="flex min-w-0 items-center gap-2">
            <Button className="lg:hidden!" type="text" aria-label="Open menu" icon={<MenuOutlined />} onClick={() => setNavOpen(true)} />
            <Button
              className="max-lg:hidden!"
              type="text"
              aria-label={collapsed ? "Expand menu" : "Collapse menu"}
              icon={collapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />}
              onClick={() => setCollapsed(!collapsed)}
            />
            {/* Where you are: the group and page, with the client you're working in when there are several. */}
            <div className="min-w-0 truncate text-[13px] font-medium text-gray-500">
              {current?.section.title ? <span>{current.section.title} / </span> : null}
              <span className="font-semibold text-gray-900">{onAccountPage ? "My account" : (current?.page.label ?? "Overview")}</span>
              {clients.length <= 1 && clientName ? <span className="max-md:hidden"> · {clientName}</span> : null}
            </div>
            {selected ? (
              <Tooltip title={isPinned ? "Unpin this page" : "Pin this page to the top of the menu"}>
                <Button
                  size="small"
                  type="text"
                  aria-label={isPinned ? "Unpin page" : "Pin page"}
                  aria-pressed={isPinned}
                  icon={isPinned ? <StarFilled className="text-amber-500!" /> : <StarOutlined />}
                  onClick={() => setPins(isPinned ? pins.filter((p) => p !== selected) : [...pins, selected])}
                />
              </Tooltip>
            ) : null}
          </div>
          <div className="flex min-w-0 items-center gap-1 sm:gap-2">
            <button type="button" className="cp-search max-md:hidden!" onClick={() => setSearching(true)}>
              <SearchOutlined />
              <span>Search…</span>
              <kbd>Ctrl K</kbd>
            </button>
            <Button className="md:hidden!" type="text" aria-label="Search pages" icon={<SearchOutlined />} onClick={() => setSearching(true)} />
            {clients.length > 1 ? (
              <Select
                aria-label="Client"
                className="w-32 sm:w-52"
                value={user.clientId}
                loading={switching}
                disabled={switching}
                options={clients.map((c) => ({ value: c.id, label: c.name }))}
                onChange={switchClient}
              />
            ) : null}
            <ThemePicker />
            <NotificationBell />
            {userMenu}
          </div>
        </Header>
        <Content className="flex-1 p-3 sm:p-6">{children}</Content>
      </Layout>
    </Layout>
  );
}
