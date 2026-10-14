import "server-only";
import { EncryptJWT, jwtDecrypt } from "jose";
import type { AuthResult, SessionUser } from "@/lib/types";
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
  user: SessionUser;
}

export function sessionFrom(result: AuthResult): Session {
  return {
    accessToken: result.accessToken,
    accessExpiresAt: Date.parse(result.expiresAt),
    refreshToken: result.refreshToken,
    refreshExpiresAt: Date.parse(result.refreshExpiresAt),
    user: result.user,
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
    return session && session.refreshExpiresAt > Date.now() ? session : null;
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
