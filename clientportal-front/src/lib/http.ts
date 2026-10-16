// Browser-side calls to the portal's own server (same origin). The server holds the tokens;
// the browser sends only its cookie and a header proving the request came from this app.

export class HttpError extends Error {
  constructor(
    readonly status: number,
    message: string,
    readonly code?: string,
  ) {
    super(message);
    this.name = "HttpError";
  }
}

/** The agency that runs this client is suspended or on hold (the server's code for it). */
export const AGENCY_SUSPENDED = "agency_suspended";

/** Where to send someone whose session ended: the sign-in page, with the reason when it is the agency's doing. */
export function signInUrl(error?: unknown): string {
  return error instanceof HttpError && error.code === AGENCY_SUSPENDED ? `/login?reason=${AGENCY_SUSPENDED}` : "/login";
}

const REQUESTED_WITH = { "X-Requested-With": "client-portal" };
const PUBLIC_PREFIXES = ["/login", "/accept-invite", "/forgot-password", "/reset-password"];

export async function request<T>(url: string, init: { method?: string; json?: unknown } = {}): Promise<T> {
  const headers: Record<string, string> = { Accept: "application/json", ...REQUESTED_WITH };
  if (init.json !== undefined) headers["Content-Type"] = "application/json";

  let response: Response;
  try {
    response = await fetch(url, {
      method: init.method ?? "GET",
      headers,
      body: init.json === undefined ? undefined : JSON.stringify(init.json),
      credentials: "same-origin",
      cache: "no-store",
    });
  } catch {
    throw new HttpError(0, "Can't reach the portal. Check your connection.");
  }

  const onPublicPage = typeof window !== "undefined" && PUBLIC_PREFIXES.some((p) => window.location.pathname.startsWith(p));
  if (response.status === 401 && typeof window !== "undefined" && !onPublicPage && !url.startsWith("/api/auth/")) {
    // The session ended: back to sign-in with a full page load so no signed-in state survives in memory.
    window.location.assign("/login");
  }

  const text = await response.text();
  let body: unknown;
  try {
    body = text ? JSON.parse(text) : undefined;
  } catch {
    body = undefined;
  }
  if (!response.ok) {
    const failure = body as { error?: string; code?: string } | undefined;
    const error = new HttpError(response.status, failure?.error ?? "The request failed.", failure?.code);
    // The agency was suspended while they were working: the server ended their session, so they go to sign-in and are told why.
    if (error.code === AGENCY_SUSPENDED && typeof window !== "undefined" && !onPublicPage && !url.startsWith("/api/auth/")) window.location.assign(signInUrl(error));
    throw error;
  }
  return body as T;
}

/** Sends a multipart form (a file upload) to one of this app's own upload routes. */
export async function upload<T>(url: string, form: FormData): Promise<T> {
  let response: Response;
  try {
    response = await fetch(url, { method: "POST", headers: { ...REQUESTED_WITH, Accept: "application/json" }, body: form, credentials: "same-origin", cache: "no-store" });
  } catch {
    throw new HttpError(0, "Can't reach the portal. Check your connection.");
  }
  if (response.status === 401 && typeof window !== "undefined") window.location.assign("/login");

  const text = await response.text();
  let body: unknown;
  try {
    body = text ? JSON.parse(text) : undefined;
  } catch {
    body = undefined;
  }
  if (!response.ok) throw new HttpError(response.status, (body as { error?: string } | undefined)?.error ?? "The upload failed.");
  return body as T;
}

export const bff =<T>(path: string, init?: { method?: string; json?: unknown }) => request<T>(`/api/bff/${path}`, init);
export const auth = <T>(path: string, init?: { method?: string; json?: unknown }) => request<T>(`/api/auth/${path}`, init);
