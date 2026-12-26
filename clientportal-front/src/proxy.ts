import { NextResponse, type NextRequest } from "next/server";
import { shellEnv } from "@onepunch/client-core/server/env";
import { shellProxy } from "@onepunch/client-core/server/proxy";

/** Pages that are Client Admin's now. Links to them are in emails already sent, so their tokens are passed along. */
const MOVED = new Set(["/login", "/accept-invite", "/forgot-password", "/reset-password", "/users", "/roles", "/activity"]);

/** Runs before every page (not /api routes, which answer 401 themselves): signed-out people go to Client Admin to sign in. */
export function proxy(request: NextRequest) {
  const { pathname, search } = request.nextUrl;
  const { admin, clientportal } = shellEnv().appUrls;
  if (MOVED.has(pathname)) return NextResponse.redirect(new URL(`${pathname}${search}`, admin));
  return shellProxy(request, { appUrl: clientportal ?? request.nextUrl.origin });
}

export const config = {
  matcher: ["/((?!api/|_next/static|_next/image|favicon.ico|icon.svg).*)"],
};
