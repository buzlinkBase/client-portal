import { NextResponse, type NextRequest } from "next/server";
import { callApi } from "@/server/api-client";
import { checkRequest } from "@/server/request-guard";
import { withSession } from "@/server/with-session";

interface Ticket {
  ticket: string;
  expiresInSeconds: number;
}

/**
 * What the browser needs to open its live line: where the hub is and a short-lived ticket to open it with. The portal's tokens stay in the
 * cookie on this server; the ticket only lets a connection listen for "something changed" signals, so it is safe to hand to the browser.
 * Without PORTAL_HUB_URL (the API's address as a browser can reach it) live updates are simply off, and the bell falls back to polling.
 */
export async function POST(request: NextRequest) {
  const refused = checkRequest(request.method, request.headers);
  if (refused) return NextResponse.json({ error: refused }, { status: 403 });

  const hubUrl = process.env.PORTAL_HUB_URL?.replace(/\/+$/, "");
  if (!hubUrl) return NextResponse.json({ enabled: false });

  return withSession(
    request,
    (token, clientId) => callApi<Ticket>("notifications/hub-ticket", { method: "POST", token, clientId }),
    ({ data }) => NextResponse.json({ enabled: true, url: `${hubUrl}/hubs/portal`, ticket: data.ticket, expiresInSeconds: data.expiresInSeconds }),
  );
}
