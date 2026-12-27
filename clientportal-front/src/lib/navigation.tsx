import {
  AppstoreOutlined,
  BankOutlined,
  BarChartOutlined,
  CalendarOutlined,
  ClockCircleOutlined,
  DashboardOutlined,
  EnvironmentOutlined,
  FileDoneOutlined,
  FileProtectOutlined,
  NotificationOutlined,
  SolutionOutlined,
  StarOutlined,
  UsergroupAddOutlined,
  WalletOutlined,
} from "@ant-design/icons";
import type { NavSection } from "@onepunch/client-ui/shell/navigation";
import type { ReactNode } from "react";
import { P, can } from "@/lib/permissions";
import type { SessionUser } from "@/lib/types";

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
        page("/dtr-verification", <FileDoneOutlined />, "DTR verification", can(user, P.timeLogsView)),
        page("/analytics", <BarChartOutlined />, "Analytics", can(user, P.timeLogsView)),
        page("/personnel", <SolutionOutlined />, "Deployed personnel", can(user, P.timeLogsView)),
        page("/posting", <EnvironmentOutlined />, "Properties & posts", can(user, P.timeLogsView)),
        page("/schedule", <CalendarOutlined />, "Schedule", can(user, P.scheduleManage)),
        page("/documents", <FileProtectOutlined />, "Guard documents", can(user, P.vaultView)),
        page("/company", <BankOutlined />, "Company profile", can(user, P.vaultView)),
        page("/manpower", <UsergroupAddOutlined />, "Manpower requests", can(user, P.manpowerRequest)),
        page("/ratings", <StarOutlined />, "Rate our service", can(user, P.ratingsSubmit)),
      ],
    },
    { key: "billing", title: "Billing", icon: <WalletOutlined />, pages: [page("/billing", <WalletOutlined />, "Bills & payments", can(user, P.invoicesView))] },
    { key: "comms", title: "Communication", icon: <NotificationOutlined />, pages: [page("/notices", <NotificationOutlined />, "Notices", can(user, P.noticesView))] },
  ];
  return sections
    .map((s) => ({ ...s, pages: s.pages.filter((p) => p.show).map(({ path, label, icon }) => ({ path, label, icon })) }))
    .filter((s) => s.pages.length > 0);
}
