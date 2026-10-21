import { NextResponse, type NextRequest } from "next/server";
import { ApiError, CLIENT_HEADER } from "@/server/api-client";
import { env } from "@/server/env";
import { withSession } from "@/server/with-session";

// Only these file-returning endpoints may be fetched through this route; everything else goes through the JSON proxy.
const ALLOWED = [
  /^invoices\/[0-9a-f-]{36}\/(file|dtr-summary\.csv|print|packet\.pdf)$/i,
  /^invoices\/attachments\/[0-9a-f-]{36}\/file$/i,
  /^payments\/[0-9a-f-]{36}\/proof$/i,
  /^statements\/print$/,
  /^vault\/documents\/[0-9a-f-]{36}\/file$/i,
];

const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** Streams a file from the API (invoice, time-log summary, printable page, payment proof) using the signed-in user's session. */
export async function GET(request: NextRequest, { params }: { params: Promise<{ path: string[] }> }) {
  const path = (await params).path.join("/");
  if (!ALLOWED.some((pattern) => pattern.test(path))) return NextResponse.json({ error: "Not found." }, { status: 404 });

  // The statement is the only download with parameters, and only a date range is allowed through.
  let query = "";
  if (path === "statements/print") {
    const from = request.nextUrl.searchParams.get("from") ?? "";
    const to = request.nextUrl.searchParams.get("to") ?? "";
    if (!DATE.test(from) || !DATE.test(to)) return NextResponse.json({ error: "Choose a date range." }, { status: 400 });
    query = `?from=${from}&to=${to}`;
  }

  return withSession(
    request,
    async (token, clientId) => {
      let response: Response;
      try {
        response = await fetch(`${env().portalApiUrl.replace(/\/+$/, "")}/api/v1/${path}${query}`, {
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
          ...(disposition ? { "Content-Disposition": disposition } : {}),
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

