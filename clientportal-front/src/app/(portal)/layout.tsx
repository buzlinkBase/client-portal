import type { Metadata } from "next";
import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import type { ReactNode } from "react";
import { AgencyTheme } from "@/components/agency-theme";
import { PortalShell } from "@/components/portal-shell";
import { AGENCY_COOKIE, agencyIdOf, brandingOf } from "@/server/branding";
import { hrisOrigin } from "@/server/hris";
import { SESSION_COOKIE, openSession } from "@/server/session";

/** The agency's brand for the signed-in person, from the agency this browser signed in to; null shows the portal's own look. */
async function agencyBranding() {
  return brandingOf(agencyIdOf((await cookies()).get(AGENCY_COOKIE)?.value));
}

export async function generateMetadata(): Promise<Metadata> {
  const branding = await agencyBranding();
  return { title: branding ? `${branding.name} | Client Portal` : "Client Portal" };
}

/** Where the HRIS app's sign-in is (HRIS_APP_URL), or nothing when it isn't configured or isn't a web address. */
function hrisSignInUrl(): string | undefined {
  const origin = hrisOrigin();
  return origin ? `${origin}/login` : undefined;
}

export default async function PortalLayout({ children }: { children: ReactNode }) {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session) redirect("/login");
  const branding = await agencyBranding();
  return (
    <AgencyTheme color={branding?.primaryColor}>
      <PortalShell user={session.user} clients={session.clients} hrisUrl={hrisSignInUrl()} branding={branding}>
        {children}
      </PortalShell>
    </AgencyTheme>
  );
}
