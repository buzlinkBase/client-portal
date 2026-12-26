import "server-only";
import { APP_CLOSED, CLIENT_HEADER, COMPANY_SUSPENDED } from "@onepunch/client-core/codes";
import { ApiError } from "@onepunch/client-core/server/api-client";
import { signedHeaders } from "@onepunch/client-core/server/sign-request";
import { portalApiBase, signingKey } from "./env";

export { ApiError, CLIENT_HEADER };

/** The API's reasons for closing the portal to someone, as the codes every client app reacts to. */
const CODES: Record<string, string> = { agency_suspended: COMPANY_SUSPENDED, portal_not_in_plan: APP_CLOSED };

interface Envelope {
  message?: string;
  status?: number;
  data?: unknown;
}

function isEnvelope(value: unknown): value is Envelope {
  return typeof value === "object" && value !== null && "status" in value && "message" in value;
}

export interface CallOptions {
  method?: string;
  token?: string;
  json?: unknown;
  /** Raw JSON text to forward as-is (the BFF proxy). */
  rawBody?: string;
  forwardedFor?: string | null;
  /** The client the request is for; someone in several clients must say which (the API reads it from X-Client-Id). */
  clientId?: string;
}

export interface ApiResult<T = unknown> {
  status: number;
  data: T;
}

/** One call to the portal API with the {message,status,data} envelope removed and failures turned into ApiError. */
export async function callApi<T = unknown>(path: string, options: CallOptions = {}): Promise<ApiResult<T>> {
  const url = `${portalApiBase()}/${path.replace(/^\/+/, "")}`;
  const headers: Record<string, string> = { Accept: "application/json" };
  if (options.token) headers.Authorization = `Bearer ${options.token}`;
  if (options.forwardedFor) headers["X-Forwarded-For"] = options.forwardedFor;
  if (options.clientId) headers[CLIENT_HEADER] = options.clientId;

  let body: string | undefined;
  if (options.rawBody) body = options.rawBody;
  else if (options.json !== undefined) body = JSON.stringify(options.json);
  if (body !== undefined) headers["Content-Type"] = "application/json";

  let response: Response;
  try {
    const method = options.method ?? "GET";
    response = await fetch(url, {
      method,
      headers: signedHeaders(signingKey(), method, url, headers, body),
      body,
      cache: "no-store",
      signal: AbortSignal.timeout(20_000),
    });
  } catch {
    throw new ApiError(502, "Can't reach the portal service. Try again in a moment.");
  }

  const text = await response.text();
  let parsed: unknown;
  try {
    parsed = text ? JSON.parse(text) : undefined;
  } catch {
    parsed = undefined;
  }

  if (!response.ok) {
    if (response.status >= 500) {
      console.error(`Portal API ${response.status} for ${options.method ?? "GET"} ${url}`, text.slice(0, 2000));
      throw new ApiError(response.status, "The portal service had a problem. Try again in a moment.");
    }
    const message = isEnvelope(parsed) && parsed.message ? parsed.message : "The request failed.";
    const data = isEnvelope(parsed) ? parsed.data : undefined;
    const code = typeof data === "object" && data !== null && "code" in data && typeof data.code === "string" ? data.code : undefined;
    throw new ApiError(response.status, message, code && (CODES[code] ?? code));
  }
  return { status: response.status, data: (isEnvelope(parsed) ? parsed.data : parsed) as T };
}
