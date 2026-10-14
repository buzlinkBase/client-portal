import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import type { ReactNode } from "react";
import { PortalShell } from "@/components/portal-shell";
import { SESSION_COOKIE, openSession } from "@/server/session";

export default async function PortalLayout({ children }: { children: ReactNode }) {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session) redirect("/login");
  return <PortalShell user={session.user}>{children}</PortalShell>;
}
