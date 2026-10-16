import "server-only";
import { NextResponse, type NextRequest } from "next/server";
import type { AuthResult } from "@/lib/types";
import { AGENCY_SUSPENDED, ApiError, callApi } from "./api-client";
import { errorResponse } from "./auth-routes";
import { SESSION_COOKIE, clearedCookie, cookieOptions, openSession, sealSession, sessionFrom, type Session } from "./session";

const EXPIRY_SKEW_MS = 30_000;

// One in-flight refresh per refresh token: parallel requests must not each rotate (and kill) the same token.
const refreshing = new Map<string, Promise<Session>>();

/**
 * Rotates the tokens. A refresh stays in the client the session is working in unless `clientId` names another, which is how the
 * client switcher changes client: the API answers with that client's permissions for the same person.
 */
export function refresh(session: Session, clientId: string = session.user.clientId): Promise<Session> {
  const key = `${session.refreshToken}:${clientId}`;
  let pending = refreshing.get(key);
  if (!pending) {
    pending = callApi<AuthResult>("auth/refresh", { method: "POST", json: { refreshToken: session.refreshToken, clientId } })
      .then(({ data }) => sessionFrom(data))
      .finally(() => refreshing.delete(key));
    refreshing.set(key, pending);
  }
  return pending;
}

/**
 * Runs an authenticated API call for the signed-in user. Refreshes an expiring access token first, retries once if
 * the API refuses a token that looked valid, and rewrites the session cookie whenever the tokens rotated.
 * `send` also gets the client the session is working in, to send as the X-Client-Id header (someone in several clients must say which).
 * `build` turns the API result into the response; failures become `{ error }` JSON (and a 401 ends the session).
 */
export async function withSession<T>(
  request: NextRequest,
  send: (accessToken: string, clientId: string) => Promise<T>,
  build: (result: T) => NextResponse | Promise<NextResponse>,
): Promise<NextResponse> {
  let session = await openSession(request.cookies.get(SESSION_COOKIE)?.value);
  if (!session) return NextResponse.json({ error: "Not signed in." }, { status: 401 });

  let rotated = false;
  try {
    if (session.accessExpiresAt - EXPIRY_SKEW_MS <= Date.now()) {
      session = await refresh(session);
      rotated = true;
    }

    let result: T;
    try {
      result = await send(session.accessToken, session.user.clientId);
    } catch (error) {
      // A token that looked valid was refused: refresh once and retry once.
      if (!(error instanceof ApiError && error.status === 401 && !rotated)) throw error;
      session = await refresh(session);
      rotated = true;
      result = await send(session.accessToken, session.user.clientId);
    }

    const response = await build(result);
    if (rotated) response.cookies.set(SESSION_COOKIE, await sealSession(session), cookieOptions((session.refreshExpiresAt - Date.now()) / 1000));
    return response;
  } catch (error) {
    const response = errorResponse(error);
    // A suspended agency ends the session too: left in place, the sign-in page would bounce a signed-in person straight back.
    if (error instanceof ApiError && (error.status === 401 || error.code === AGENCY_SUSPENDED)) response.cookies.set(SESSION_COOKIE, "", clearedCookie());
    return response;
  }
}
