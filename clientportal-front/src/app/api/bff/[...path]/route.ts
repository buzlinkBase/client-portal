import { NextResponse, type NextRequest } from "next/server";
import { callApi } from "@/server/api-client";
import { checkRequest, clientIp } from "@/server/request-guard";
import { withSession } from "@/server/with-session";

/** The only API areas the browser may reach through this proxy. */
// "invoices" is for an invoice's attachment list; the API refuses client users everything else under it.
// "live" is the attendance dashboard; its agency-only parts are refused to client users by the API.
const ALLOWED_AREAS = new Set([
  "users",
  "roles",
  "sites",
  "dtr",
  "dtr-periods",
  "portal",
  "payments",
  "disputes",
  "statements",
  "vault",
  "notices",
  "ratings",
  "manpower",
  "notifications",
  "invoices",
  "live",
]);
const SEGMENT = /^[A-Za-z0-9._~-]+$/;

type Context = { params: Promise<{ path: string[] }> };

function routeFor(segments: string[] | undefined): string | null {
  if (!segments?.length || !ALLOWED_AREAS.has(segments[0])) return null;
  return segments.every((s) => s !== "." && s !== ".." && SEGMENT.test(s)) ? segments.join("/") : null;
}

async function handle(request: NextRequest, { params }: Context): Promise<NextResponse> {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });

  const apiPath = routeFor((await params).path);
  // The CSV export has its own route: this proxy only speaks JSON.
  if (!apiPath || apiPath.endsWith(".csv") || apiPath === "statements/print") return NextResponse.json({ error: "Not found." }, { status: 404 });

  const body = request.method === "GET" || request.method === "DELETE" ? undefined : await request.text();
  const target = `${apiPath}${request.nextUrl.search}`;
  const forwardedFor = clientIp(request.headers);

  return withSession(
    request,
    (token, clientId) => callApi(target, { method: request.method, token, rawBody: body, forwardedFor, clientId }),
    (result) => (result.status === 204 || result.data === undefined ? new NextResponse(null, { status: 204 }) : NextResponse.json(result.data)),
  );
}

export const GET = handle;
export const POST = handle;
export const PUT = handle;
export const PATCH = handle;
export const DELETE = handle;

