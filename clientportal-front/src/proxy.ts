import { NextResponse, type NextRequest } from "next/server";
import { SESSION_COOKIE, openSession } from "@/server/session";

const PUBLIC_PATHS = new Set(["/login", "/accept-invite", "/forgot-password", "/reset-password"]);

/**
 * Runs before every page request (not /api routes, which answer 401 themselves). No valid session means the
 * sign-in page. The real authorization is the API's; this only decides what to render.
 */
export async function proxy(request: NextRequest) {
  const { pathname } = request.nextUrl;
  const session = await openSession(request.cookies.get(SESSION_COOKIE)?.value);

  if (!session) {
    return PUBLIC_PATHS.has(pathname) ? NextResponse.next() : NextResponse.redirect(new URL("/login", request.url));
  }
  if (pathname === "/login" || pathname === "/forgot-password") {
    return NextResponse.redirect(new URL("/", request.url));
  }
  return NextResponse.next();
}

export const config = {
  matcher: ["/((?!api|_next/static|_next/image|favicon.ico|icon.svg).*)"],
};
