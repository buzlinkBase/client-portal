import { NextResponse, type NextRequest } from "next/server";
import { ApiError } from "@/server/api-client";
import { errorResponse } from "@/server/auth-routes";
import { checkRequest } from "@/server/request-guard";
import { CLIENT_PREFERENCE_COOKIE, SESSION_COOKIE, clearedCookie, clientPreferenceOptions, cookieOptions, openSession, sealSession } from "@/server/session";
import { refresh } from "@/server/with-session";

/**
 * Asks the API again what this person may do, in the client they are working in. The live line calls it when it hears that access changed:
 * if they have been switched off (or their client has) the API refuses, the session ends and the browser goes to sign-in; otherwise the
 * session picks up their new permissions.
 */
export async function POST(request: NextRequest) {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });

  const session = await openSession(request.cookies.get(SESSION_COOKIE)?.value);
  if (!session) return NextResponse.json({ error: "Not signed in." }, { status: 401 });

  try {
    const next = await refresh(session);
    const response = NextResponse.json({ user: next.user, clients: next.clients });
    response.cookies.set(SESSION_COOKIE, await sealSession(next), cookieOptions((next.refreshExpiresAt - Date.now()) / 1000));
    // If their client closed and they were moved to another, that is where they will want to be next time too.
    if (next.user.clientId !== session.user.clientId) response.cookies.set(CLIENT_PREFERENCE_COOKIE, next.user.clientId, clientPreferenceOptions());
    return response;
  } catch (error) {
    const response = errorResponse(error);
    // A refusal here means they no longer have access: the session ends rather than lingering with permissions they lost.
    if (error instanceof ApiError && (error.status === 401 || error.status === 403)) response.cookies.set(SESSION_COOKIE, "", clearedCookie());
    return response;
  }
}
