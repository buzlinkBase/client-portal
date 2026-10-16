import type { NextRequest } from "next/server";
import { openSessionRoute } from "@/server/auth-routes";
import { CLIENT_PREFERENCE_COOKIE } from "@/server/session";

/** Adds the client they last worked in as a hint (never as a demand: the API ignores it if they no longer belong to it). */
function withPreference(body: string, preferred: string | undefined): string {
  if (!preferred) return body;
  try {
    const parsed = JSON.parse(body) as Record<string, unknown>;
    return JSON.stringify({ ...parsed, preferredClientId: preferred });
  } catch {
    return body;
  }
}

export const POST = (request: NextRequest) =>
  openSessionRoute(request, "auth/login", (body) => withPreference(body, request.cookies.get(CLIENT_PREFERENCE_COOKIE)?.value));
