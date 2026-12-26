import type { Metadata } from "next";
import type { ReactNode } from "react";
import { pageShell } from "@onepunch/client-core/server/page";
import { PortalShell } from "@/components/portal-shell";
import { hrisOrigin } from "@/server/hris";
import { portalPage } from "@/server/page";

export async function generateMetadata(): Promise<Metadata> {
  const shell = await pageShell();
  const company = shell.state === "ready" ? shell.view.branding?.name : undefined;
  return { title: company ? `${company} | Client Portal` : "Client Portal" };
}

/** Where the HRIS app's sign-in is (HRIS_APP_URL), or nothing when it isn't configured or isn't a web address. */
function hrisSignInUrl(): string | undefined {
  const origin = hrisOrigin();
  return origin ? `${origin}/login` : undefined;
}

export default async function PortalLayout({ children }: { children: ReactNode }) {
  const { view, user } = await portalPage();
  return (
    <PortalShell view={view} user={user} hrisUrl={hrisSignInUrl()}>
      {children}
    </PortalShell>
  );
}
