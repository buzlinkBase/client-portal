import { NextResponse, type NextRequest } from "next/server";
import { ApiError } from "@/server/api-client";
import { errorResponse } from "@/server/auth-routes";
import { checkRequest } from "@/server/request-guard";
import { CLIENT_PREFERENCE_COOKIE, SESSION_COOKIE, clearedCookie, clientPreferenceOptions, cookieOptions, openSession, sealSession } from "@/server/session";
import { refresh } from "@/server/with-session";

/**
 * Moves a signed-in person who belongs to several clients to another one. Only a client already in their session is accepted;
 * the API then answers with that client's permissions for them, and the cookie is resealed so every later call is for it.
 */
export async function POST(request: NextRequest) {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });

  const session = await openSession(request.cookies.get(SESSION_COOKIE)?.value);
  if (!session) return NextResponse.json({ error: "Not signed in." }, { status: 401 });

  let clientId: unknown;
  try {
    clientId = ((await request.json()) as { clientId?: unknown }).clientId;
  } catch {
    return NextResponse.json({ error: "Choose a client." }, { status: 400 });
  }
  if (typeof clientId !== "string" || !session.clients.some((c) => c.id === clientId)) {
    return NextResponse.json({ error: "You don't have access to that client." }, { status: 403 });
  }
  if (clientId === session.user.clientId) return NextResponse.json({ user: session.user, clients: session.clients });

  try {
    const next = await refresh(session, clientId);
    const response = NextResponse.json({ user: next.user, clients: next.clients });
    response.cookies.set(SESSION_COOKIE, await sealSession(next), cookieOptions((next.refreshExpiresAt - Date.now()) / 1000));
    // The next sign-in opens the client they just chose.
    response.cookies.set(CLIENT_PREFERENCE_COOKIE, next.user.clientId, clientPreferenceOptions());
    return response;
  } catch (error) {
    const response = errorResponse(error);
    if (error instanceof ApiError && error.status === 401) response.cookies.set(SESSION_COOKIE, "", clearedCookie());
    return response;
  }
}
