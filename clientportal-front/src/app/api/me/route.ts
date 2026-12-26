import { NextResponse, type NextRequest } from "next/server";
import { forgetAccess } from "@onepunch/client-core/server/access";
import type { SessionUser } from "@/lib/types";
import { callApi } from "@/server/api-client";
import { withSession } from "@/server/with-session";

/** What the signed-in person may do in the portal now. The live line asks when it hears that access changed. */
export const GET = (request: NextRequest) =>
  withSession(
    request,
    (token, clientId) => callApi<SessionUser>("me", { token, clientId }),
    ({ data }) => {
      // The page may load again because of the answer, and must not be built from what was remembered before the change.
      forgetAccess();
      return NextResponse.json(data);
    },
  );
