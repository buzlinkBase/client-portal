import {
  AppstoreOutlined,
  BankOutlined,
  BarChartOutlined,
  ClockCircleOutlined,
  DashboardOutlined,
  FileProtectOutlined,
  HistoryOutlined,
  NotificationOutlined,
  SafetyCertificateOutlined,
  SettingOutlined,
  SolutionOutlined,
  StarOutlined,
  TeamOutlined,
  UsergroupAddOutlined,
  WalletOutlined,
} from "@ant-design/icons";
import type { ReactNode } from "react";
import { P, can } from "@/lib/permissions";
import type { SessionUser } from "@/lib/types";

export interface NavPage {
  /** The page's path. */
  path: string;
  label: string;
  icon: ReactNode;
}

export interface NavSection {
  key: string;
  /** Null for the pages that sit at the top of the menu on their own. */
  title: string | null;
  icon: ReactNode;
  pages: NavPage[];
}

/**
 * The pages this person may open, grouped by what they come here to do; a group with nothing they may open is left out. The sidebar, the
 * breadcrumbs, the menu search and pinned pages all read this one list.
 */
export function navSections(user: SessionUser): NavSection[] {
  const page = (path: string, icon: ReactNode, label: string, show: boolean) => ({ path, icon, label, show });
  const sections = [
    { key: "main", title: null, icon: <DashboardOutlined />, pages: [page("/", <DashboardOutlined />, "Overview", true)] },
    {
      key: "service",
      title: "Service",
      icon: <AppstoreOutlined />,
      pages: [
        page("/time-logs", <ClockCircleOutlined />, "Time logs", can(user, P.timeLogsView)),
        page("/analytics", <BarChartOutlined />, "Analytics", can(user, P.timeLogsView)),
        page("/personnel", <SolutionOutlined />, "Deployed personnel", can(user, P.timeLogsView)),
        page("/documents", <FileProtectOutlined />, "Guard documents", can(user, P.vaultView)),
        page("/company", <BankOutlined />, "Company profile", can(user, P.vaultView)),
        page("/manpower", <UsergroupAddOutlined />, "Manpower requests", can(user, P.manpowerRequest)),
        page("/ratings", <StarOutlined />, "Rate our service", can(user, P.ratingsSubmit)),
      ],
    },
    { key: "billing", title: "Billing", icon: <WalletOutlined />, pages: [page("/billing", <WalletOutlined />, "Bills & payments", can(user, P.invoicesView))] },
    { key: "comms", title: "Communication", icon: <NotificationOutlined />, pages: [page("/notices", <NotificationOutlined />, "Notices", can(user, P.noticesView))] },
    {
      key: "admin",
      title: "Administration",
      icon: <SettingOutlined />,
      pages: [
        page("/users", <TeamOutlined />, "Users", can(user, P.usersView)),
        page("/roles", <SafetyCertificateOutlined />, "Roles", can(user, P.rolesManage) || can(user, P.usersAssignRoles)),
        page("/activity", <HistoryOutlined />, "Activity log", user.isClientAdmin),
      ],
    },
  ];
  return sections
    .map((s) => ({ ...s, pages: s.pages.filter((p) => p.show).map(({ path, label, icon }) => ({ path, label, icon })) }))
    .filter((s) => s.pages.length > 0);
}

/** The page an address is on: the deepest one whose path it starts with ("/" only matches itself). */
export function pageAt(sections: NavSection[], pathname: string): { section: NavSection; page: NavPage } | undefined {
  return sections
    .flatMap((section) => section.pages.map((page) => ({ section, page })))
    .filter(({ page }) => (page.path === "/" ? pathname === "/" : pathname === page.path || pathname.startsWith(`${page.path}/`)))
    .sort((a, b) => b.page.path.length - a.page.path.length)[0];
}
