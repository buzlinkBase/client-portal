"use client";

import { ClockCircleOutlined, DashboardOutlined, ExclamationCircleOutlined, NotificationOutlined, StarOutlined, FileTextOutlined, ProfileOutlined, LogoutOutlined, MenuOutlined, RocketOutlined, SafetyCertificateOutlined, TeamOutlined, WalletOutlined } from "@ant-design/icons";
import { useQueryClient } from "@tanstack/react-query";
import { App, Button, Drawer, Layout, Menu, Select, Tooltip } from "antd";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { useState, type ReactNode } from "react";
import { BrandMark } from "@/components/brand-mark";
import { NotificationBell } from "@/components/notification-bell";
import { ThemePicker } from "@/components/theme-picker";
import { HttpError, auth, signInUrl } from "@/lib/http";
import { useLiveConnection } from "@/lib/live";
import { P, can } from "@/lib/permissions";
import { LIVE_KEY, NOTIFICATIONS_KEY } from "@/lib/queries";
import type { BrandingView, ClientChoice, SessionUser } from "@/lib/types";

const { Header, Sider, Content } = Layout;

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

  useLiveConnection({
    onAccessChanged: () => void revalidate(),
    onNotification: () => void queryClient.invalidateQueries({ queryKey: NOTIFICATIONS_KEY }),
    onAttendance: () => void queryClient.invalidateQueries({ queryKey: LIVE_KEY }),
  });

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

  const items = [
    { key: "/", icon: <DashboardOutlined />, label: <Link href="/">Overview</Link>, show: true },
    { key: "/time-logs", icon: <ClockCircleOutlined />, label: <Link href="/time-logs">Time logs</Link>, show: can(user, P.timeLogsView) },
    { key: "/invoices", icon: <FileTextOutlined />, label: <Link href="/invoices">Invoices</Link>, show: can(user, P.invoicesView) },
    { key: "/payments", icon: <WalletOutlined />, label: <Link href="/payments">Payments</Link>, show: can(user, P.paymentsView) },
    { key: "/statements", icon: <ProfileOutlined />, label: <Link href="/statements">Statement</Link>, show: can(user, P.invoicesView) },
    { key: "/disputes", icon: <ExclamationCircleOutlined />, label: <Link href="/disputes">Disputes</Link>, show: can(user, P.disputesView) },
    { key: "/documents", icon: <SafetyCertificateOutlined />, label: <Link href="/documents">Guard documents</Link>, show: can(user, P.vaultView) },
    { key: "/manpower", icon: <TeamOutlined />, label: <Link href="/manpower">Manpower requests</Link>, show: can(user, P.manpowerRequest) },
    { key: "/ratings", icon: <StarOutlined />, label: <Link href="/ratings">Rate our service</Link>, show: can(user, P.ratingsSubmit) },
    { key: "/notices", icon: <NotificationOutlined />, label: <Link href="/notices">Notices</Link>, show: can(user, P.noticesView) },
    { key: "/users", icon: <TeamOutlined />, label: <Link href="/users">Users</Link>, show: can(user, P.usersView) },
    { key: "/roles", icon: <SafetyCertificateOutlined />, label: <Link href="/roles">Roles</Link>, show: can(user, P.rolesManage) || can(user, P.usersAssignRoles) },
  ]
    .filter((item) => item.show)
    .map(({ show: _show, ...item }) => item);

  const selected = items.find((i) => i.key !== "/" && pathname.startsWith(i.key))?.key ?? "/";

  async function signOut() {
    await auth("logout", { method: "POST" }).catch(() => undefined);
    window.location.assign("/login");
  }

  const brand = (
    <div className="flex items-center gap-3 px-5 py-5">
      <BrandMark branding={branding} className="size-9 shrink-0" />
      <div className="min-w-0">
        <div className="truncate text-lg leading-tight font-semibold text-primary">{branding?.name ?? "Client Portal"}</div>
        {branding ? <div className="text-[10px] font-semibold tracking-widest text-gray-500 uppercase">Client Portal</div> : null}
      </div>
    </div>
  );
  // Choosing a page closes the drawer (it does nothing when the sidebar is the one showing).
  const navMenu = <Menu mode="inline" selectedKeys={[selected]} items={items} className="border-e-0!" onClick={() => setNavOpen(false)} />;
  const tryHris = hrisUrl ? (
    <div className="px-4 py-4">
      <Tooltip title="Use the same email and password. You'll set up your own company and get a free trial." placement="right">
        <Button block icon={<RocketOutlined />} href={hrisUrl} target="_blank" rel="noopener noreferrer">
          Try One Punch HRIS
        </Button>
      </Tooltip>
    </div>
  ) : null;

  return (
    // The whole window is the layout: the sidebar and top bar stay put and the content area fills the height under the bar, however little
    // a page has on it.
    <Layout className="min-h-dvh">
      {/* From the lg breakpoint up the sidebar is always there; below it the same menu opens as a drawer from the top bar's menu button. */}
      <Sider theme="light" width={220} className="sticky top-0 h-dvh overflow-y-auto border-r border-gray-100 max-lg:hidden!">
        {brand}
        {navMenu}
        {tryHris}
      </Sider>
      <Drawer placement="left" size={280} open={navOpen} onClose={() => setNavOpen(false)} rootClassName="lg:hidden!" classNames={{ body: "p-0!" }}>
        {brand}
        {navMenu}
        {tryHris}
      </Drawer>
      <Layout className="min-h-dvh min-w-0">
        <Header className="sticky top-0 z-10 flex items-center justify-between gap-2 border-b border-gray-100 px-3 sm:gap-3 sm:px-6">
          <Button className="lg:hidden!" type="text" aria-label="Open menu" icon={<MenuOutlined />} onClick={() => setNavOpen(true)} />
          <div className="ml-auto flex min-w-0 items-center gap-2 sm:gap-3">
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
            <span className="hidden text-sm text-gray-600 md:inline">{user.fullName}</span>
            <Button icon={<LogoutOutlined />} aria-label="Sign out" onClick={signOut}>
              <span className="max-sm:sr-only">Sign out</span>
            </Button>
          </div>
        </Header>
        <Content className="flex-1 p-3 sm:p-6">{children}</Content>
      </Layout>
    </Layout>
  );
}
