import "server-only";
import { shellEnv } from "@onepunch/client-core/server/env";

/** Where the portal endpoints live on the HRIS API (the portal is a module of it, under /api/v1/portal). */
export function portalApiBase(): string {
  const { portalApiUrl } = shellEnv();
  if (!portalApiUrl) throw new Error("Invalid server configuration: PORTAL_API_URL is required");
  return `${portalApiUrl.replace(/\/+$/, "")}/api/v1/portal`;
}

/** Signs the calls to the API (hrms-api ClientPortal:ApiSigningKey). Unset: calls go unsigned. */
export const signingKey = () => shellEnv().portalKey;
