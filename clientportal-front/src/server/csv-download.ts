import { NextResponse, type NextRequest } from "next/server";
import { ApiError, CLIENT_HEADER } from "@/server/api-client";
import { portalApiBase } from "@/server/env";
import { withSession } from "@/server/with-session";

/** One CSV export the browser may download: the API path and the query parameters passed through to it. */
export interface CsvExport {
  apiPath: string;
  params: readonly string[];
  fallbackName: string;
}

/** Streams the API's CSV to the browser as a download. CSV is text, so it does not go through the JSON proxy. */
export function proxyCsv(request: NextRequest, target: CsvExport) {
  const search = new URLSearchParams();
  for (const key of target.params) {
    const value = request.nextUrl.searchParams.get(key);
    if (value) search.set(key, value);
  }

  return withSession(
    request,
    async (token, clientId) => {
      const query = search.toString();
      const url = `${portalApiBase()}/${target.apiPath}${query ? `?${query}` : ""}`;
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
        headers: { "Content-Type": "text/csv; charset=utf-8", "Content-Disposition": disposition ?? `attachment; filename="${target.fallbackName}"` },
      }),
  );
}
