import { NextResponse, type NextRequest } from "next/server";
import { callApi } from "@/server/api-client";
import { checkRequest, clientIp } from "@/server/request-guard";
import { SESSION_COOKIE, clearedCookie } from "@/server/session";
import { withSession } from "@/server/with-session";

/**
 * The signed-in person changes their own password. The API checks the current one and ends every session of the account, so this session's
 * cookie is dropped too and the browser sends the person to sign in with the new password.
 */
export async function POST(request: NextRequest) {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });

  const body = await request.text();
  return withSession(
    request,
    (token, clientId) => callApi("account/password", { method: "PUT", token, rawBody: body, clientId, forwardedFor: clientIp(request.headers) }),
    () => {
      const response = NextResponse.json({ changed: true });
      response.cookies.set(SESSION_COOKIE, "", clearedCookie());
      return response;
    },
  );
}
