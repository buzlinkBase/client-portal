import { NextResponse, type NextRequest } from "next/server";
import { callApi } from "@/server/api-client";
import { hrisOrigin } from "@/server/hris";
import { checkRequest } from "@/server/request-guard";
import { withSession } from "@/server/with-session";

/**
 * "Try One Punch HRIS": asks the API for a one-time code for the signed-in person and answers with the HRIS address that redeems it, so the
 * HRIS opens already signed in. The code works once and for about a minute; the portal's own tokens never leave this server.
 */
export async function POST(request: NextRequest) {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });

  const origin = hrisOrigin();
  if (!origin) return NextResponse.json({ error: "One Punch HRIS isn't set up for this portal." }, { status: 404 });

  return withSession(
    request,
    (token, clientId) => callApi<{ code: string }>("hris-handoff", { method: "POST", token, clientId }),
    ({ data }) => NextResponse.json({ url: `${origin}/portal-handoff?code=${encodeURIComponent(data.code)}` }),
  );
}
