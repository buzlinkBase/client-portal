import { NextResponse, type NextRequest } from "next/server";
import { callApi } from "@/server/api-client";
import { checkRequest } from "@/server/request-guard";
import { SESSION_COOKIE, clearedCookie, openSession } from "@/server/session";

export async function POST(request: NextRequest) {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });

  const session = await openSession(request.cookies.get(SESSION_COOKIE)?.value);
  if (session) {
    // Best effort: the cookie is dropped either way, the API call just revokes the refresh token early.
    await callApi("auth/logout", { method: "POST", json: { refreshToken: session.refreshToken } }).catch(() => undefined);
  }
  const response = NextResponse.json({ ok: true });
  response.cookies.set(SESSION_COOKIE, "", clearedCookie());
  return response;
}
