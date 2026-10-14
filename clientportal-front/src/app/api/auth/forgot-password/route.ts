import { NextResponse, type NextRequest } from "next/server";
import { callApi } from "@/server/api-client";
import { errorResponse } from "@/server/auth-routes";
import { checkRequest, clientIp } from "@/server/request-guard";

export async function POST(request: NextRequest) {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });
  try {
    await callApi("auth/forgot-password", { method: "POST", rawBody: await request.text(), forwardedFor: clientIp(request.headers) });
    return NextResponse.json({ ok: true });
  } catch (error) {
    return errorResponse(error);
  }
}
