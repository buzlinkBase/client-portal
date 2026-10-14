"use client";

import { ClockCircleOutlined, DashboardOutlined, ExclamationCircleOutlined, NotificationOutlined, StarOutlined, FileTextOutlined, ProfileOutlined, LogoutOutlined, SafetyCertificateOutlined, TeamOutlined, WalletOutlined } from "@ant-design/icons";
import { Button, Layout, Menu } from "antd";
import Link from "next/link";
import { usePathname } from "next/navigation";
import type { ReactNode } from "react";
import { auth } from "@/lib/http";
import { P, can } from "@/lib/permissions";
import type { SessionUser } from "@/lib/types";

const { Header, Sider, Content } = Layout;

export function PortalShell({ user, children }: { user: SessionUser; children: ReactNode }) {
  const pathname = usePathname();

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

  return (
    <Layout className="min-h-screen">
      <Sider breakpoint="lg" collapsedWidth={0} theme="light" width={220}>
        <div className="px-6 py-5 text-lg font-semibold text-[#1DA081]">Client Portal</div>
        <Menu mode="inline" selectedKeys={[selected]} items={items} />
      </Sider>
      <Layout>
        <Header className="flex items-center justify-end gap-3">
          <span className="text-sm text-gray-600">{user.fullName}</span>
          <Button icon={<LogoutOutlined />} onClick={signOut}>
            Sign out
          </Button>
        </Header>
        <Content className="p-4 sm:p-6">{children}</Content>
      </Layout>
    </Layout>
  );
}
