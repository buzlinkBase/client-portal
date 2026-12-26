"use client";

import { EditOutlined } from "@ant-design/icons";
import { useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useMemo, type ReactNode } from "react";
import type { ShellView } from "@onepunch/client-core/types";
import { ClientShell } from "@onepunch/client-ui/shell/client-shell";
import { CompanyTheme } from "@onepunch/client-ui/theme/company-theme";
import { NotificationBell } from "@/components/notification-bell";
import { request } from "@/lib/http";
import { useLiveConnection } from "@/lib/live";
import { navSections } from "@/lib/navigation";
import { P, can } from "@/lib/permissions";
import { LIVE_KEY, NOTIFICATIONS_KEY } from "@/lib/queries";
import type { SessionUser } from "@/lib/types";

const SIGNATURE_PATH = "/account";

/** The portal inside the frame every client app shares: its own menu, notifications, and live updates. */
export function PortalShell({ view, user, children }: { view: ShellView; user: SessionUser; children: ReactNode }) {
  const pathname = usePathname();
  const router = useRouter();
  const queryClient = useQueryClient();
  const sections = useMemo(() => navSections(user), [user]);

  // What this person may do changed: if it differs from what the page was made with, it loads again. When they lost the portal altogether,
  // `request` has already reacted to the refusal.
  async function revalidate() {
    const now = await request<SessionUser>("/api/me").catch(() => null);
    const list = (u: SessionUser) => [...u.permissions].sort().join();
    if (now && (list(now) !== list(user) || now.isClientAdmin !== user.isClientAdmin)) window.location.reload();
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

  return (
    <CompanyTheme color={view.branding?.primaryColor}>
      <ClientShell
        view={view}
        app="clientportal"
        sections={sections}
        pathname={pathname}
        link={Link}
        onNavigate={(path) => router.push(path)}
        accountItems={can(user, P.invoicesView) ? [{ key: "signature", label: "My signature", href: SIGNATURE_PATH, icon: <EditOutlined /> }] : []}
        title={pathname === SIGNATURE_PATH ? "My signature" : undefined}
        headerExtra={<NotificationBell />}
      >
        {children}
      </ClientShell>
    </CompanyTheme>
  );
}
