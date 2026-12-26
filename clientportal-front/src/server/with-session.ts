import "server-only";
import type { NextRequest, NextResponse } from "next/server";
import { inApp } from "@onepunch/client-core/server/in-app";
import { withClient } from "@onepunch/client-core/server/with-client";

/**
 * Runs a call to the portal's API for the signed-in person, in the client they work in. The session, its renewal, the cross-site check and
 * "this page was made for another client" are the client shell's (withClient). `send` may run twice, so read the request's body before this.
 */
export const withSession = <T>(
  request: NextRequest,
  send: (accessToken: string, clientId: string) => Promise<T>,
  build: (result: T) => NextResponse | Promise<NextResponse>,
): Promise<NextResponse> =>
  withClient(request, async (context) => build(await inApp("clientportal", context, () => send(context.token, context.client.clientEntityId))));
