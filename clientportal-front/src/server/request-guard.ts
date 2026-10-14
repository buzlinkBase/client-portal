import "server-only";

export const REQUESTED_WITH_HEADER = "x-requested-with";
export const REQUESTED_WITH_VALUE = "client-portal";

const SAFE_METHODS = new Set(["GET", "HEAD", "OPTIONS"]);

function isSameOrigin(origin: string | null, host: string | null): boolean {
  if (!origin) return true;
  if (!host) return false;
  try {
    return new URL(origin).host === host;
  } catch {
    return false;
  }
}

/**
 * CSRF defence on top of SameSite=Strict cookies: a state-changing request must carry the custom
 * header and, when the browser says where it came from, come from this same host.
 * Returns null when fine, otherwise the reason it was refused.
 */
export function checkRequest(method: string, headers: Headers): string | null {
  if (SAFE_METHODS.has(method.toUpperCase())) return null;
  if (headers.get(REQUESTED_WITH_HEADER) !== REQUESTED_WITH_VALUE) return "Missing request header.";
  const host = headers.get("x-forwarded-host") ?? headers.get("host");
  if (!isSameOrigin(headers.get("origin"), host)) return "Cross-site request refused.";
  return null;
}

/** Client address as seen by our own reverse proxy (the right-most trusted hop), for the API's per-IP limits. */
export function clientIp(headers: Headers): string | null {
  const chain = (headers.get("x-forwarded-for") ?? "")
    .split(",")
    .map((hop) => hop.trim())
    .filter(Boolean);
  return chain[chain.length - 1] ?? null;
}
