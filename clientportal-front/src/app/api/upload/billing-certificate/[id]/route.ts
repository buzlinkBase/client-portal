import { NextResponse, type NextRequest } from "next/server";
import { ApiError, CLIENT_HEADER } from "@/server/api-client";
import { env, portalApiBase } from "@/server/env";
import { checkRequest } from "@/server/request-guard";
import { signedHeaders } from "@/server/sign-request";
import { withSession } from "@/server/with-session";

const ID = /^[0-9a-f-]{36}$/i;
// The API takes up to 6 MB for the whole request; the file itself is checked there (type, size, count).
const MAX_BYTES = 6 * 1024 * 1024;

type Context = { params: Promise<{ id: string }> };

/** Passes the client's BIR 2307 certificate for one of its payments on to the API, using the signed-in user's session. */
export async function POST(request: NextRequest, { params }: Context) {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });

  const { id } = await params;
  if (!ID.test(id)) return NextResponse.json({ error: "Not found." }, { status: 404 });

  let incoming: FormData;
  try {
    incoming = await request.formData();
  } catch {
    return NextResponse.json({ error: "Choose a file to upload." }, { status: 400 });
  }
  const file = incoming.get("file");
  if (!(file instanceof File) || file.size === 0) return NextResponse.json({ error: "Choose a file to upload." }, { status: 400 });
  if (file.size > MAX_BYTES) return NextResponse.json({ error: "The file is larger than 5 MB." }, { status: 413 });

  // Only the file goes on: serialised once, so the request can be signed over exactly the bytes sent.
  const outgoing = new FormData();
  outgoing.append("file", file, file.name);
  const packed = new Response(outgoing);
  const type = packed.headers.get("content-type") ?? "multipart/form-data";
  const body = await packed.arrayBuffer();

  return withSession(
    request,
    async (token, clientId) => {
      const url = `${portalApiBase()}/billing/payments/${id}/certificate`;
      let response: Response;
      try {
        response = await fetch(url, {
          method: "POST",
          headers: signedHeaders(env().signingKey, "POST", url, { Accept: "application/json", Authorization: `Bearer ${token}`, [CLIENT_HEADER]: clientId, "Content-Type": type }, body),
          body,
          cache: "no-store",
          signal: AbortSignal.timeout(60_000),
        });
      } catch {
        throw new ApiError(502, "Can't reach the portal service. Try again in a moment.");
      }
      let parsed: { message?: string; data?: unknown } | undefined;
      try {
        parsed = (await response.json()) as typeof parsed;
      } catch {
        parsed = undefined;
      }
      if (!response.ok) {
        throw new ApiError(response.status >= 500 ? 502 : response.status, parsed?.message || "The upload failed.");
      }
      return parsed?.data ?? parsed;
    },
    (data) => NextResponse.json(data),
  );
}
