import "server-only";
import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { cache } from "react";
import { shellEnv } from "@onepunch/client-core/server/env";
import { pageShell } from "@onepunch/client-core/server/page";
import { signInUrl } from "@onepunch/client-core/server/proxy";
import { SESSION_COOKIE, openSession } from "@onepunch/client-core/server/session";
import type { ShellView } from "@onepunch/client-core/types";
import { can } from "@/lib/permissions";
import type { SessionUser } from "@/lib/types";
import { ApiError, callApi } from "./api-client";

/** The signed-in person: what every client app knows of them, and who they are in the portal. Sends anyone who can't be here to Client Admin. */
export const portalPage = cache(async (): Promise<{ view: ShellView; user: SessionUser }> => {
  const shell = await pageShell();
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (shell.state === "signed-out" || !session) redirect(signInUrl());
  // Client Admin's home shows what they can open, or says why nothing is.
  const home = new URL("/", shellEnv().appUrls.admin).toString();
  if (shell.state === "unavailable" || !shell.view.apps.some((app) => app.key === "clientportal")) redirect(home);

  let user: SessionUser;
  try {
    user = (await callApi<SessionUser>("me", { token: session.accessToken, clientId: shell.view.client.id })).data;
  } catch (error) {
    // Refused: the portal was closed for them a moment ago. Anything else is an outage, for the error page.
    if (error instanceof ApiError && error.status < 500) redirect(home);
    throw error;
  }
  return { view: shell.view, user };
});

/** The person, for a page that needs a permission; without it they go to the overview. */
export async function requireUser(permission?: string): Promise<SessionUser> {
  const { user } = await portalPage();
  if (permission && !can(user, permission)) redirect("/");
  return user;
}
