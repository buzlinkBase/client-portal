import "server-only";
import { z } from "zod";

const schema = z.object({
  PORTAL_API_URL: z.string().url("PORTAL_API_URL must be a URL"),
  SESSION_SECRET: z.string().min(1, "SESSION_SECRET is required"),
  PORTAL_SIGNING_KEY: z.string().optional(),
});

export interface ServerEnv {
  portalApiUrl: string;
  /** 32 bytes, from SESSION_SECRET (base64). */
  sessionKey: Uint8Array;
  /** Signs the calls to the API (hrms-api ClientPortal:ApiSigningKey). Unset: calls go unsigned. */
  signingKey?: string;
}

let cached: ServerEnv | null = null;

/** Parsed lazily (not at import) so `next build` doesn't need the runtime secrets. */
export function env(): ServerEnv {
  if (cached) return cached;
  const parsed = schema.safeParse(process.env);
  if (!parsed.success) {
    throw new Error(`Invalid server configuration: ${parsed.error.issues.map((i) => i.message).join("; ")}`);
  }
  const key = Buffer.from(parsed.data.SESSION_SECRET, "base64");
  if (key.length !== 32) {
    throw new Error("SESSION_SECRET must be 32 random bytes, base64-encoded.");
  }
  cached = {
    portalApiUrl: parsed.data.PORTAL_API_URL,
    sessionKey: new Uint8Array(key),
    signingKey: parsed.data.PORTAL_SIGNING_KEY || undefined,
  };
  return cached;
}

/** Where the portal endpoints live on the HRIS API (the portal is a module of it, under /api/v1/portal). */
export function portalApiBase(): string {
  return `${env().portalApiUrl.replace(/\/+$/, "")}/api/v1/portal`;
}
