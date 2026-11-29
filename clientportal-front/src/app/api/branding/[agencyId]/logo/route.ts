import { NextResponse, type NextRequest } from "next/server";
import { agencyIdOf } from "@/server/branding";
import { env, portalApiBase } from "@/server/env";
import { signedHeaders } from "@/server/sign-request";

const IMAGE_TYPES = new Set(["image/png", "image/jpeg", "image/webp"]);

/**
 * The agency's logo, passed through from the portal service so the browser only ever talks to this app. Public like the sign-in page (an
 * agency's logo is what it puts on everything it sends its clients); only the three plain image types are let through.
 */
export async function GET(_request: NextRequest, context: { params: Promise<{ agencyId: string }> }) {
  const agencyId = agencyIdOf((await context.params).agencyId);
  if (!agencyId) return new NextResponse(null, { status: 404 });

  let upstream: Response;
  try {
    const url = `${portalApiBase()}/branding/${agencyId}/logo`;
    upstream = await fetch(url, {
      headers: signedHeaders(env().signingKey, "GET", url),
      cache: "no-store",
      signal: AbortSignal.timeout(10_000),
    });
  } catch {
    return new NextResponse(null, { status: 502 });
  }

  const type = upstream.headers.get("content-type")?.split(";")[0].trim().toLowerCase() ?? "";
  if (!upstream.ok || !IMAGE_TYPES.has(type)) return new NextResponse(null, { status: 404 });

  return new NextResponse(await upstream.arrayBuffer(), {
    headers: {
      "Content-Type": type,
      "Cache-Control": "public, max-age=300",
      "X-Content-Type-Options": "nosniff",
      "Content-Security-Policy": "default-src 'none'; sandbox",
    },
  });
}
