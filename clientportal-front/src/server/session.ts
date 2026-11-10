import "server-only";
import { EncryptJWT, jwtDecrypt } from "jose";
import type { AuthResult, ClientChoice, SessionUser } from "@/lib/types";
import { env } from "./env";

export const SESSION_COOKIE = "cp_session";

/**
 * What the portal keeps for a signed-in client user. It lives only in an encrypted, httpOnly cookie:
 * the browser's JavaScript never sees the tokens inside it.
 */
export interface Session {
  accessToken: string;
  /** Epoch ms. */
  accessExpiresAt: number;
  refreshToken: string;
  /** Epoch ms. */
  refreshExpiresAt: number;
  /** The client this session is working in (`user.clientId`) with that client's permissions. */
  user: SessionUser;
  /** Every client the person can switch between; one entry for someone in a single client. */
  clients: ClientChoice[];
}

export function sessionFrom(result: AuthResult): Session {
  return {
    accessToken: result.accessToken,
    accessExpiresAt: Date.parse(result.expiresAt),
    refreshToken: result.refreshToken,
    refreshExpiresAt: Date.parse(result.refreshExpiresAt),
    user: result.user,
    clients: result.clients?.length ? result.clients : [{ id: result.user.clientId, name: "" }],
  };
}

/**
 * A refresh the API could not check access for (a platform service was down): the tokens are new, but who the person is and what they
 * may do is what the session already held. Every API request is checked afresh anyway, so this only keeps them signed in through an outage.
 */
export function sessionWithNewTokens(session: Session, result: AuthResult): Session {
  return {
    ...session,
    accessToken: result.accessToken,
    accessExpiresAt: Date.parse(result.expiresAt),
    refreshToken: result.refreshToken,
    refreshExpiresAt: Date.parse(result.refreshExpiresAt),
  };
}

export function sealSession(session: Session): Promise<string> {
  return new EncryptJWT({ session })
    .setProtectedHeader({ alg: "dir", enc: "A256GCM" })
    .setIssuedAt()
    .setExpirationTime(`${Math.max(1, Math.floor((session.refreshExpiresAt - Date.now()) / 1000))}s`)
    .encrypt(env().sessionKey);
}

export async function openSession(token: string | undefined): Promise<Session | null> {
  if (!token) return null;
  try {
    const { payload } = await jwtDecrypt(token, env().sessionKey, { contentEncryptionAlgorithms: ["A256GCM"], keyManagementAlgorithms: ["dir"] });
    const session = payload.session as Session | undefined;
    if (!session || session.refreshExpiresAt <= Date.now()) return null;
    // A cookie sealed before the client switcher existed has no list: it is just the one client it was signed in to.
    return { ...session, clients: session.clients ?? [{ id: session.user.clientId, name: "" }] };
  } catch {
    // Tampered, expired, or sealed under a rotated secret: all mean "not signed in".
    return null;
  }
}

function secureCookies(): boolean {
  const override = process.env.COOKIE_SECURE;
  return override ? override.toLowerCase() !== "false" : process.env.NODE_ENV === "production";
}

/** Strict + httpOnly: sent only on this site's own requests, invisible to scripts. */
export function cookieOptions(maxAgeSeconds: number) {
  return {
    httpOnly: true,
    secure: secureCookies(),
    sameSite: "strict" as const,
    path: "/",
    maxAge: Math.max(0, Math.floor(maxAgeSeconds)),
  };
}

export const clearedCookie = () => cookieOptions(0);

/**
 * The client the person last worked in, kept after they sign out so the next sign-in opens it. Only a hint (the API ignores it if they no
 * longer belong to that client), so it carries no secret and outliving the session does no harm; it is dropped only when the browser clears it.
 */
export const CLIENT_PREFERENCE_COOKIE = "cp_client";

export const clientPreferenceOptions = () => cookieOptions(60 * 60 * 24 * 365);
