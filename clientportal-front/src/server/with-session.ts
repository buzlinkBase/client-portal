import "server-only";
import { NextResponse, type NextRequest } from "next/server";
import type { AuthResult } from "@/lib/types";
import { AGENCY_SUSPENDED, ApiError, callApi } from "./api-client";
import { errorResponse } from "./auth-routes";
import { SESSION_COOKIE, clearedCookie, cookieOptions, openSession, sealSession, sessionFrom, sessionWithNewTokens, type Session } from "./session";

const EXPIRY_SKEW_MS = 30_000;

/**
 * How long a finished refresh is remembered. A refresh token is single-use (AuthApi revokes it on use), and a page fires several requests
 * at once, all carrying the same cookie: requests that arrive after one of them rotated the tokens, but before the browser stored the new
 * cookie, would present the spent token, get a 401 and sign the person out. Within this window they get the rotated session instead.
 */
const GRACE_MS = 60_000;

interface Refreshes {
  /** In flight, by refresh token and client. */
  pending: Map<string, Promise<Session>>;
  /** Finished: the session a refresh token was rotated into, and when. */
  done: Map<string, { session: Session; at: number }>;
}

// Kept on globalThis, not in this module: Next loads each route handler (bff, download, export, ticket, auth, ...) as its own module,
// so a module-level map would only coordinate requests to the same route, and a page calls many routes at once.
const shared = globalThis as typeof globalThis & { __portalRefreshes?: Refreshes };
const refreshes: Refreshes = (shared.__portalRefreshes ??= { pending: new Map(), done: new Map() });

const keyOf = (refreshToken: string, clientId: string) => `${refreshToken}:${clientId}`;

/**
 * A refresh asked to move to another client got new tokens but could not check access (a platform service was down). The move cannot be
 * confirmed, yet the old refresh token is spent, so the caller must still store <see cref="session"/> (the person as they were, new tokens).
 */
export class UncheckedRefresh extends Error {
  constructor(readonly session: Session) {
    super("Access could not be checked.");
    this.name = "UncheckedRefresh";
  }
}

/** The newest session a remembered refresh leads to: a rotated session may itself have been rotated since. */
function remembered(key: string, clientId: string): Session | null {
  const now = Date.now();
  for (const [k, entry] of refreshes.done) if (now - entry.at > GRACE_MS) refreshes.done.delete(k);

  let found: Session | null = null;
  let next = refreshes.done.get(key);
  for (let hops = 0; next && hops < 10; hops++) {
    found = next.session;
    next = refreshes.done.get(keyOf(found.refreshToken, clientId));
  }
  return found;
}

/**
 * Rotates the tokens. A refresh stays in the client the session is working in unless `clientId` names another, which is how the
 * client switcher changes client: the API answers with that client's permissions for the same person. Parallel and just-late requests
 * with the same token share one rotation (see GRACE_MS), across every route of this server.
 */
export function refresh(session: Session, clientId: string = session.user.clientId): Promise<Session> {
  const key = keyOf(session.refreshToken, clientId);
  const recent = remembered(key, clientId);
  if (recent) return Promise.resolve(recent);

  let pending = refreshes.pending.get(key);
  if (!pending) {
    pending = callApi<AuthResult>("auth/refresh", { method: "POST", json: { refreshToken: session.refreshToken, clientId } })
      .then(({ data }) => {
        if (data.degraded) {
          // The tokens are new but a platform service was down, so access could not be checked: keep the person as they were.
          const kept = sessionWithNewTokens(session, data);
          refreshes.done.set(keyOf(session.refreshToken, session.user.clientId), { session: kept, at: Date.now() });
          // A plain refresh carries on with the new tokens; a move to another client cannot be confirmed, but the tokens are still theirs.
          if (clientId !== session.user.clientId) throw new UncheckedRefresh(kept);
          return kept;
        }
        const next = sessionFrom(data);
        refreshes.done.set(key, { session: next, at: Date.now() });
        return next;
      })
      .finally(() => refreshes.pending.delete(key));
    refreshes.pending.set(key, pending);
  }
  return pending;
}

/**
 * Runs an authenticated API call for the signed-in user. Refreshes an expiring access token first, retries once if
 * the API refuses a token that looked valid, and rewrites the session cookie whenever the tokens rotated.
 * `send` also gets the client the session is working in, to send as the X-Client-Id header (someone in several clients must say which).
 * `build` turns the API result into the response; failures become `{ error }` JSON (and a 401 ends the session).
 */
export async function withSession<T>(
  request: NextRequest,
  send: (accessToken: string, clientId: string) => Promise<T>,
  build: (result: T) => NextResponse | Promise<NextResponse>,
): Promise<NextResponse> {
  let session = await openSession(request.cookies.get(SESSION_COOKIE)?.value);
  if (!session) return NextResponse.json({ error: "Not signed in." }, { status: 401 });

  let rotated = false;
  try {
    if (session.accessExpiresAt - EXPIRY_SKEW_MS <= Date.now()) {
      session = await refresh(session);
      rotated = true;
    }

    let result: T;
    try {
      result = await send(session.accessToken, session.user.clientId);
    } catch (error) {
      // A token that looked valid was refused: refresh once and retry once.
      if (!(error instanceof ApiError && error.status === 401 && !rotated)) throw error;
      session = await refresh(session);
      rotated = true;
      result = await send(session.accessToken, session.user.clientId);
    }

    const response = await build(result);
    if (rotated) response.cookies.set(SESSION_COOKIE, await sealSession(session), cookieOptions((session.refreshExpiresAt - Date.now()) / 1000));
    return response;
  } catch (error) {
    const response = errorResponse(error);
    // A suspended agency ends the session too: left in place, the sign-in page would bounce a signed-in person straight back.
    if (error instanceof ApiError && (error.status === 401 || error.code === AGENCY_SUSPENDED)) response.cookies.set(SESSION_COOKIE, "", clearedCookie());
    // The refresh above already spent the old refresh token. Whatever failed after it (a platform service down, a timeout), the browser must
    // still be given the new tokens, or its next refresh presents a spent token and signs the person out for no fault of their own.
    else if (rotated) response.cookies.set(SESSION_COOKIE, await sealSession(session), cookieOptions((session.refreshExpiresAt - Date.now()) / 1000));
    return response;
  }
}
