import "server-only";
import { NextResponse, type NextRequest } from "next/server";
import type { AuthResult } from "@/lib/types";
import { ApiError, callApi } from "./api-client";
import { checkRequest, clientIp } from "./request-guard";
import { SESSION_COOKIE, cookieOptions, sealSession, sessionFrom } from "./session";

export const errorResponse = (error: unknown) =>
  error instanceof ApiError
    ? NextResponse.json({ error: error.message }, { status: error.status })
    : NextResponse.json({ error: "Something went wrong." }, { status: 500 });

/**
 * Shared shape of the anonymous auth endpoints that open a session (login, accept-invite):
 * forward the JSON to the API, keep the tokens in the encrypted cookie, return only the user.
 */
export async function openSessionRoute(request: NextRequest, apiPath: string): Promise<NextResponse> {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });

  try {
    const { data } = await callApi<AuthResult>(apiPath, {
      method: "POST",
      rawBody: await request.text(),
      forwardedFor: clientIp(request.headers),
    });
    const session = sessionFrom(data);
    const response = NextResponse.json({ user: session.user });
    response.cookies.set(SESSION_COOKIE, await sealSession(session), cookieOptions((session.refreshExpiresAt - Date.now()) / 1000));
    return response;
  } catch (error) {
    return errorResponse(error);
  }
}
