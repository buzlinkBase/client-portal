import "server-only";
import { env, portalApiBase } from "./env";
import { signedHeaders } from "./sign-request";

/** An API call that failed: the HTTP status and a message safe to show the user. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
    /** A stable reason from the API for the few refusals the page words itself, e.g. "agency_suspended". */
    readonly code?: string,
  ) {
    super(message);
    this.name = "ApiError";
  }
}

/** The agency that runs this client is suspended or on hold: nobody of its clients can use the portal for now. */
export const AGENCY_SUSPENDED = "agency_suspended";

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

/** The header the portal API reads the working client from. */
export const CLIENT_HEADER = "X-Client-Id";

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
      headers: signedHeaders(env().signingKey, method, url, headers, body),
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
    throw new ApiError(response.status, message, code);
  }
  return { status: response.status, data: (isEnvelope(parsed) ? parsed.data : parsed) as T };
}
