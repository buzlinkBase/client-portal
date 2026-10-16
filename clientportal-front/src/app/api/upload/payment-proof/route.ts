import { NextResponse, type NextRequest } from "next/server";
import { ApiError, CLIENT_HEADER } from "@/server/api-client";
import { env } from "@/server/env";
import { checkRequest } from "@/server/request-guard";
import { withSession } from "@/server/with-session";

const MAX_BYTES = 12 * 1024 * 1024;

/** Forwards a proof-of-payment upload (multipart) to the API with the signed-in user's session. */
export async function POST(request: NextRequest) {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });
  if (Number(request.headers.get("content-length") ?? 0) > MAX_BYTES) return NextResponse.json({ error: "The file is too large." }, { status: 413 });

  let form: FormData;
  try {
    form = await request.formData();
  } catch {
    return NextResponse.json({ error: "The upload could not be read." }, { status: 400 });
  }

  return withSession(
    request,
    async (token, clientId) => {
      let response: Response;
      try {
        response = await fetch(`${env().portalApiUrl.replace(/\/+$/, "")}/api/v1/payments/proof`, {
          method: "POST",
          headers: { Authorization: `Bearer ${token}`, [CLIENT_HEADER]: clientId },
          body: form,
          cache: "no-store",
          signal: AbortSignal.timeout(60_000),
        });
      } catch {
        throw new ApiError(502, "Can't reach the portal service. Try again in a moment.");
      }
      const text = await response.text();
      let parsed: { message?: string; data?: unknown } = {};
      try {
        parsed = text ? JSON.parse(text) : {};
      } catch {
        // not JSON: fall through to the generic message
      }
      if (!response.ok) throw new ApiError(response.status >= 500 ? 502 : response.status, parsed.message || "The upload failed.");
      return parsed.data;
    },
    (data) => NextResponse.json(data ?? {}),
  );
}
