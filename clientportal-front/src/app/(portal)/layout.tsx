import type { Metadata } from "next";
import type { ReactNode } from "react";
import { pageShell } from "@onepunch/client-core/server/page";
import { PortalShell } from "@/components/portal-shell";
import { portalPage } from "@/server/page";

export async function generateMetadata(): Promise<Metadata> {
  const shell = await pageShell();
  const company = shell.state === "ready" ? shell.view.branding?.name : undefined;
  return { title: company ? `${company} | Client Portal` : "Client Portal" };
}

export default async function PortalLayout({ children }: { children: ReactNode }) {
  const { view, user } = await portalPage();
  return (
    <PortalShell view={view} user={user}>
      {children}
    </PortalShell>
  );
}
