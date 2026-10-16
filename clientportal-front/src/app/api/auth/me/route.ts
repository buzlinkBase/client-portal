import { NextResponse, type NextRequest } from "next/server";
import { SESSION_COOKIE, openSession } from "@/server/session";

export async function GET(request: NextRequest) {
  const session = await openSession(request.cookies.get(SESSION_COOKIE)?.value);
  return session ? NextResponse.json({ user: session.user, clients: session.clients }) : NextResponse.json({ error: "Not signed in." }, { status: 401 });
}
