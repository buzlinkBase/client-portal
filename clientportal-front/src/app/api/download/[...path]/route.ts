import { NextResponse, type NextRequest } from "next/server";
import { ApiError, CLIENT_HEADER } from "@/server/api-client";
import { portalApiBase } from "@/server/env";
import { withSession } from "@/server/with-session";

// Only these file-returning endpoints may be fetched through this route; everything else goes through the JSON proxy.
const ALLOWED = [
  /^vault\/documents\/[0-9a-f-]{36}\/file$/i,
  /^vault\/company\/documents\/[0-9a-f-]{36}\/file$/i,
  /^dtr-periods\/[0-9a-f-]{36}\/summary\.pdf$/i,
  /^billing\/bills\/[0-9a-f-]{36}\/bill\.(pdf|xlsx)$/i,
  /^billing\/payments\/[0-9a-f-]{36}\/files\/[0-9a-f-]{36}$/i,
  /^billing\/payment-proofs\/[0-9a-f-]{36}\/files\/[0-9a-f-]{36}$/i,
];

// These take their period as query parameters (from, to: dates); nothing else is passed on.
const WITH_PERIOD = [/^billing\/statement\.(pdf|xlsx)$/i];
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The address on the API: the path, plus the period for the files that take one. Null when the request is not one of the allowed files. */
function apiTarget(path: string, search: URLSearchParams): string | null {
  if (ALLOWED.some((pattern) => pattern.test(path))) return path;
  if (!WITH_PERIOD.some((pattern) => pattern.test(path))) return null;
  const from = search.get("from") ?? "";
  const to = search.get("to") ?? "";
  return DATE.test(from) && DATE.test(to) ? `${path}?${new URLSearchParams({ from, to })}` : null;
}

const VIEWABLE = /^(application\/pdf|image\/(png|jpeg))$/i;

/** True when the person asked to view the file and the browser can show it safely. */
const viewInline = (request: NextRequest, type: string) => request.nextUrl.searchParams.get("view") === "1" && VIEWABLE.test(type.split(";")[0].trim());

/** The API's disposition with "attachment" swapped for "inline", keeping the file name. */
const inlineDisposition = (disposition: string | null) => (disposition ? disposition.replace(/^\s*attachment/i, "inline") : "inline");

/** Streams a file from the API (a guard document, a period summary, a bill, a statement) using the signed-in user's session. */
export async function GET(request: NextRequest, { params }: { params: Promise<{ path: string[] }> }) {
  const target = apiTarget((await params).path.join("/"), request.nextUrl.searchParams);
  if (!target) return NextResponse.json({ error: "Not found." }, { status: 404 });

  return withSession(
    request,
    async (token, clientId) => {
      let response: Response;
      try {
        response = await fetch(`${portalApiBase()}/${target}`, {
          headers: { Authorization: `Bearer ${token}`, [CLIENT_HEADER]: clientId },
          cache: "no-store",
          signal: AbortSignal.timeout(60_000),
        });
      } catch {
        throw new ApiError(502, "Can't reach the portal service. Try again in a moment.");
      }
      if (!response.ok) {
        let message = "The download failed.";
        try {
          message = ((await response.json()) as { message?: string }).message || message;
        } catch {
          // keep the generic message
        }
        throw new ApiError(response.status >= 500 ? 502 : response.status, message);
      }
      return {
        body: await response.arrayBuffer(),
        type: response.headers.get("content-type") ?? "application/octet-stream",
        disposition: response.headers.get("content-disposition"),
      };
    },
    ({ body, type, disposition }) =>
      new NextResponse(body, {
        headers: {
          "Content-Type": type,
          // ?view=1 shows a PDF or picture in the browser tab instead of saving it; anything else still downloads.
          ...(viewInline(request, type) ? { "Content-Disposition": inlineDisposition(disposition) } : disposition ? { "Content-Disposition": disposition } : {}),
          // A downloaded file must never be interpreted by the browser as something else.
          "X-Content-Type-Options": "nosniff",
          // Browsers refuse to show a PDF under a sandbox policy, and their PDF viewer isolates it anyway.
          "Content-Security-Policy":
            type === "application/pdf"
              ? "default-src 'none'; style-src 'unsafe-inline'; img-src data:"
              : "default-src 'none'; style-src 'unsafe-inline'; img-src data:; sandbox",
        },
      }),
  );
}

