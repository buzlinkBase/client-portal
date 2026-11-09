import "server-only";

/** The HRIS app (HRIS_APP_URL) as an origin, or undefined when it is unset or not an http(s) address. */
export function hrisOrigin(): string | undefined {
  try {
    const url = new URL(process.env.HRIS_APP_URL ?? "");
    return url.protocol === "https:" || url.protocol === "http:" ? url.origin : undefined;
  } catch {
    return undefined;
  }
}
