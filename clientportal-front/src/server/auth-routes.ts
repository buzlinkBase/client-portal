import "server-only";
import { NextResponse, type NextRequest } from "next/server";
import type { AuthResult } from "@/lib/types";
import { ApiError, callApi } from "./api-client";
import { AGENCY_COOKIE, currentAgency } from "./branding";
import { checkRequest, clientIp } from "./request-guard";
import { CLIENT_PREFERENCE_COOKIE, SESSION_COOKIE, clientPreferenceOptions, cookieOptions, sealSession, sessionFrom } from "./session";

export function errorResponse(error: unknown): NextResponse {
  if (error instanceof ApiError) return NextResponse.json({ error: error.message, code: error.code }, { status: error.status });
  // Not something the API said: a fault in this server itself (a bad setting, a bug). The browser only ever sees the generic line, so the
  // real reason must reach the server log or it can't be found.
  console.error("Unexpected error in the portal web server", error);
  return NextResponse.json({ error: "Something went wrong." }, { status: 500 });
}

/**
 * Shared shape of the anonymous auth endpoints that open a session (login, accept-invite):
 * forward the JSON to the API, keep the tokens in the encrypted cookie, return only the user.
 */
export async function openSessionRoute(request: NextRequest, apiPath: string, shapeBody?: (body: string) => string): Promise<NextResponse> {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });

  try {
    const body = await request.text();
    const { data } = await callApi<AuthResult>(apiPath, {
      method: "POST",
      rawBody: shapeBody ? shapeBody(body) : body,
      forwardedFor: clientIp(request.headers),
    });
    const session = sessionFrom(data);
    const response = NextResponse.json({ user: session.user });
    response.cookies.set(SESSION_COOKIE, await sealSession(session), cookieOptions((session.refreshExpiresAt - Date.now()) / 1000));
    // Remember where they ended up, so the next sign-in opens the same client.
    response.cookies.set(CLIENT_PREFERENCE_COOKIE, session.user.clientId, clientPreferenceOptions());
    // And whose brand to show on the sign-in page and in the top bar.
    const agencyId = await currentAgency(session.accessToken, session.user.clientId);
    if (agencyId) response.cookies.set(AGENCY_COOKIE, agencyId, clientPreferenceOptions());
    return response;
  } catch (error) {
    return errorResponse(error);
  }
}
