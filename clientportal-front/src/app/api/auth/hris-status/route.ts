import { NextResponse, type NextRequest } from "next/server";
import { callApi } from "@/server/api-client";
import { withSession } from "@/server/with-session";

/**
 * Whether the signed-in person already uses the HRIS with a company of their own. The "Try HRIS" banner may only stay closed for good when
 * they do; otherwise it comes back, since they haven't tried it yet.
 */
export async function GET(request: NextRequest) {
  return withSession(
    request,
    (token, clientId) => callApi<{ hasCompany: boolean }>("hris-handoff/status", { token, clientId }),
    ({ data }) => NextResponse.json({ hasCompany: data.hasCompany }),
  );
}
