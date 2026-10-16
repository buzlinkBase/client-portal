import { NextResponse, type NextRequest } from "next/server";
import { ApiError, CLIENT_HEADER } from "@/server/api-client";
import { env } from "@/server/env";
import { withSession } from "@/server/with-session";

const ALLOWED_PARAMS = ["from", "to", "siteId", "postId", "shift", "guard"];

/** Streams the API's CSV to the browser as a download. The CSV is text, so it does not go through the JSON proxy. */
export async function GET(request: NextRequest) {
  const search = new URLSearchParams();
  for (const key of ALLOWED_PARAMS) {
    const value = request.nextUrl.searchParams.get(key);
    if (value) search.set(key, value);
  }

  return withSession(
    request,
    async (token, clientId) => {
      const url = `${env().portalApiUrl.replace(/\/+$/, "")}/api/v1/dtr/export.csv?${search}`;
      let response: Response;
      try {
        response = await fetch(url, {
          headers: { Authorization: `Bearer ${token}`, [CLIENT_HEADER]: clientId },
          cache: "no-store",
          signal: AbortSignal.timeout(60_000),
        });
      } catch {
        throw new ApiError(502, "Can't reach the portal service. Try again in a moment.");
      }
      if (!response.ok) {
        const text = await response.text();
        let message = "The export failed.";
        try {
          message = (JSON.parse(text) as { message?: string }).message || message;
        } catch {
          // keep the generic message
        }
        throw new ApiError(response.status >= 500 ? 502 : response.status, message);
      }
      return { body: await response.arrayBuffer(), disposition: response.headers.get("content-disposition") };
    },
    ({ body, disposition }) =>
      new NextResponse(body, {
        headers: { "Content-Type": "text/csv; charset=utf-8", "Content-Disposition": disposition ?? 'attachment; filename="time-logs.csv"' },
      }),
  );
}
