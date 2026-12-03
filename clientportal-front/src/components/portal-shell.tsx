"use client";

import {
  BarChartOutlined,
  ClockCircleOutlined,
  CloseOutlined,
  DashboardOutlined,
  DownOutlined,
  HistoryOutlined,
  ExportOutlined,
  FileProtectOutlined,
  LogoutOutlined,
  MenuOutlined,
  NotificationOutlined,
  RocketOutlined,
  SafetyCertificateOutlined,
  StarOutlined,
  TeamOutlined,
  UserOutlined,
  UsergroupAddOutlined,
  WalletOutlined,
} from "@ant-design/icons";
import { useQueryClient } from "@tanstack/react-query";
import { App, Avatar, Button, Drawer, Dropdown, Layout, Select, Tooltip } from "antd";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { useEffect, useState, type ReactNode } from "react";
import { BrandMark } from "@/components/brand-mark";
import { NotificationBell } from "@/components/notification-bell";
import { ThemePicker } from "@/components/theme-picker";
import { HttpError, auth, signInUrl } from "@/lib/http";
import { useLiveConnection } from "@/lib/live";
import { P, can } from "@/lib/permissions";
import { LIVE_KEY, NOTIFICATIONS_KEY } from "@/lib/queries";
import type { BrandingView, ClientChoice, SessionUser } from "@/lib/types";

const { Header, Sider, Content } = Layout;

/** localStorage flag (suffixed with the person's id): this person already uses the HRIS with a company of their own, so the button says "Go to HRIS". */
const HRIS_COMPANY_KEY = "cp_hris_has_company";

/** "Ana Dela Cruz" -> "AD"; falls back to the first letter of whatever there is. */
function initialsOf(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean);
  if (words.length === 0) return "?";
  return (words.length === 1 ? words[0].slice(0, 2) : words[0][0] + words[words.length - 1][0]).toUpperCase();
}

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
  const hrisCompanyKey = `${HRIS_COMPANY_KEY}:${user.id}`;

  useEffect(() => {
    if (!hrisUrl) return;
    try {
      if (localStorage.getItem(hrisCompanyKey) === "1") {
        setHrisMode("go");
        return;
      }
    } catch {
      // Storage blocked: just ask.
    }
    let cancelled = false;
    auth<{ hasCompany: boolean }>("hris-status")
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

  // The menu is grouped by what people come here to do; a group with nothing they may open is left out. The key is the page's path.
  const page = (key: string, icon: ReactNode, label: string, show: boolean) => ({ key, icon, label, show });
  const sections = [
    { key: "main", title: null, pages: [page("/", <DashboardOutlined />, "Overview", true)] },
    {
      key: "service",
      title: "Service",
      pages: [
        page("/time-logs", <ClockCircleOutlined />, "Time logs", can(user, P.timeLogsView)),
        page("/analytics", <BarChartOutlined />, "Analytics", can(user, P.timeLogsView)),
        page("/documents", <FileProtectOutlined />, "Guard documents", can(user, P.vaultView)),
        page("/manpower", <UsergroupAddOutlined />, "Manpower requests", can(user, P.manpowerRequest)),
        page("/ratings", <StarOutlined />, "Rate our service", can(user, P.ratingsSubmit)),
      ],
    },
    { key: "billing", title: "Billing", pages: [page("/billing", <WalletOutlined />, "Bills & payments", can(user, P.invoicesView))] },
    { key: "comms", title: "Communication", pages: [page("/notices", <NotificationOutlined />, "Notices", can(user, P.noticesView))] },
    {
      key: "admin",
      title: "Administration",
      pages: [
        page("/users", <TeamOutlined />, "Users", can(user, P.usersView)),
        page("/roles", <SafetyCertificateOutlined />, "Roles", can(user, P.rolesManage) || can(user, P.usersAssignRoles)),
        page("/activity", <HistoryOutlined />, "Activity log", user.isClientAdmin),
      ],
    },
  ]
    .map((s) => ({ ...s, pages: s.pages.filter((p) => p.show) }))
    .filter((s) => s.pages.length > 0);

  // The open page is the deepest one whose path the address starts with ("/" only matches itself).
  // "My account" lives in the avatar menu, not the sidebar, so while it is open no sidebar row is highlighted.
  const onAccountPage = pathname === "/account" || pathname.startsWith("/account/");
  const selected = onAccountPage
    ? ""
    : (sections
        .flatMap((s) => s.pages)
        .filter((p) => (p.key === "/" ? pathname === "/" : pathname === p.key || pathname.startsWith(`${p.key}/`)))
        .sort((a, b) => b.key.length - a.key.length)[0]?.key ?? "/");
  const currentSection = sections.find((s) => s.pages.some((p) => p.key === selected));
  const currentPage = currentSection?.pages.find((p) => p.key === selected);
  const clientName = clients.find((c) => c.id === user.clientId)?.name;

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

  const brand = (
    // A long company name wraps onto a second line instead of being cut off at one; only an extreme one is clipped, and hovering shows it whole.
    <div className="flex items-center gap-3 border-b border-gray-100 px-4 py-4">
      <BrandMark branding={branding} className="size-10 shrink-0" />
      <div className="min-w-0 flex-1">
        <div title={branding?.name ?? "Client Portal"} className="line-clamp-2 text-sm leading-snug font-semibold wrap-break-word text-gray-900">
          {branding?.name ?? "Client Portal"}
        </div>
        <div className="mt-0.5 text-[10px] font-semibold tracking-widest text-gray-500 uppercase">Client Portal</div>
      </div>
    </div>
  );

  // Rounded rows with an accent fill for the open page. Choosing a page closes the drawer (it does nothing when the sidebar is showing).
  const navList = (
    <nav aria-label="Main" className="flex flex-col gap-5 px-3 py-4">
      {sections.map((s) => (
        <div key={s.key} className="flex flex-col gap-0.5">
          {s.title ? <div className="px-3 pb-1 text-[11px] font-semibold tracking-wider text-gray-500 uppercase">{s.title}</div> : null}
          {s.pages.map((p) => {
            const active = p.key === selected;
            return (
              <Link
                key={p.key}
                href={p.key}
                aria-current={active ? "page" : undefined}
                onClick={() => setNavOpen(false)}
                className={`flex items-center gap-3 rounded-lg px-3 py-2 text-sm no-underline transition-colors ${
                  active ? "bg-primary/10 font-semibold text-primary" : "text-gray-600 hover:bg-gray-100 hover:text-gray-900"
                }`}
              >
                <span className="text-base leading-none">{p.icon}</span>
                <span className="truncate">{p.label}</span>
              </Link>
            );
          })}
        </div>
      ))}
    </nav>
  );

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
    ) : trialClosed ? null : (
      <div className="m-3 rounded-xl border border-primary/25 bg-primary/10 p-3">
        <div className="mb-1 flex items-start justify-between gap-2">
          <div className="text-sm font-semibold text-gray-900">Try One Punch HRIS</div>
          <button type="button" aria-label="Close" onClick={() => setTrialClosed(true)} className="cursor-pointer border-0 bg-transparent p-0 text-xs text-gray-500 hover:text-gray-700">
            <CloseOutlined />
          </button>
        </div>
        <p className="m-0 mb-3 text-xs text-gray-600">Free HR &amp; payroll trial. You're signed in automatically.</p>
        <Button block type="primary" icon={<RocketOutlined />} loading={openingHris} onClick={() => void openHris()}>
          Try HRIS
        </Button>
      </div>
    );

  // The same column in the sidebar and the drawer: brand on top, the menu scrolling in the middle, the HRIS entry always at the bottom.
  const navColumn = (
    <div className="flex h-full min-h-0 flex-col">
      {brand}
      <div className="min-h-0 flex-1 overflow-y-auto">{navList}</div>
      <div className="shrink-0">{hris}</div>
    </div>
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
      <button type="button" aria-label="Account menu" className="flex cursor-pointer items-center gap-2 rounded-full border-0 bg-transparent py-1 pr-2 pl-1 transition-colors hover:bg-gray-100">
        <Avatar size={32} className="bg-primary/15! font-semibold text-primary!">
          {initialsOf(user.fullName)}
        </Avatar>
        <span className="hidden max-w-32 truncate text-sm text-gray-700 md:inline">{user.fullName}</span>
        <DownOutlined className="hidden text-[10px] text-gray-400 md:inline" />
      </button>
    </Dropdown>
  );

  return (
    // The whole window is the layout: the sidebar and top bar stay put and the content area fills the height under the bar, however little
    // a page has on it.
    <Layout className="min-h-dvh">
      {/* From the lg breakpoint up the sidebar is always there; below it the same menu opens as a drawer from the top bar's menu button. */}
      <Sider theme="light" width={236} className="sticky! top-0 h-dvh! self-start overflow-hidden [&>.ant-layout-sider-children]:h-full border-r border-gray-100 max-lg:hidden!">
        {navColumn}
      </Sider>
      <Drawer placement="left" size={290} open={navOpen} onClose={() => setNavOpen(false)} rootClassName="lg:hidden!" classNames={{ body: "p-0!" }}>
        {navColumn}
      </Drawer>
      <Layout className="min-h-dvh min-w-0">
        <Header className="sticky top-0 z-10 flex items-center justify-between gap-2 border-b border-gray-100 px-3 sm:gap-3 sm:px-6">
          <div className="flex min-w-0 items-center gap-2">
            <Button className="lg:hidden!" type="text" aria-label="Open menu" icon={<MenuOutlined />} onClick={() => setNavOpen(true)} />
            {/* Where you are: the group and page, with the client you're working in when there are several. */}
            <div className="min-w-0 truncate text-sm text-gray-500">
              {currentSection?.title ? <span>{currentSection.title} / </span> : null}
              <span className="font-semibold text-gray-900">{onAccountPage ? "My account" : (currentPage?.label ?? "Overview")}</span>
              {clients.length <= 1 && clientName ? <span className="max-md:hidden"> · {clientName}</span> : null}
            </div>
          </div>
          <div className="flex min-w-0 items-center gap-1 sm:gap-2">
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
