import "server-only";
import { cookies } from "next/headers";
import { isValidHexColor } from "@/lib/brand-palette";
import type { BrandingView } from "@/lib/types";
import { ApiError, callApi } from "./api-client";

/**
 * The agency whose brand to show, remembered after sign-in so the sign-in page can show it before anyone signs in again. Only a hint:
 * it names a brand that anyone may read, so it carries no secret and outliving the session does no harm.
 */
export const AGENCY_COOKIE = "cp_agency";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** The id if it is one (it ends up in a request path and a cookie, so nothing else is let through). */
export function agencyIdOf(value: string | null | undefined): string | null {
  return value && GUID.test(value) ? value.toLowerCase() : null;
}

interface BrandingDto {
  agencyId: string;
  name: string;
  hasLogo: boolean;
  shortName?: string;
  version: number;
  primaryColor?: string | null;
}

export function toView(dto: BrandingDto): BrandingView {
  return {
    name: dto.name,
    shortName: dto.shortName?.trim() || null,
    // It ends up in the page's styles, so only a plain hex colour is let through.
    primaryColor: isValidHexColor(dto.primaryColor) ? dto.primaryColor : null,
    logoUrl: dto.hasLogo ? `/api/branding/${dto.agencyId}/logo?v=${dto.version}` : null,
  };
}

// A brand changes rarely and every sign-in page view asks for it: remember each answer (including "none") for a short while.
const REMEMBER_MS = 60_000;
const known = new Map<string, { at: number; view: BrandingView | null }>();

/** The agency's brand, or null when it has none or the portal service can't be reached (the portal's own look is the fallback). */
export async function brandingOf(agencyId: string | null): Promise<BrandingView | null> {
  if (!agencyId) return null;
  const hit = known.get(agencyId);
  if (hit && Date.now() - hit.at < REMEMBER_MS) return hit.view;

  try {
    const { data } = await callApi<BrandingDto>(`branding/${agencyId}`);
    const view = toView(data);
    known.set(agencyId, { at: Date.now(), view });
    return view;
  } catch (error) {
    // Not found is an answer (the agency has no brand yet); anything else is a hiccup, not worth remembering.
    if (error instanceof ApiError && error.status === 404) known.set(agencyId, { at: Date.now(), view: null });
    return null;
  }
}

/** The brand for a signed-out page: a link may name the agency (?agency=...), otherwise it is the one this browser last signed in to. */
export async function signedOutBranding(agency?: string): Promise<BrandingView | null> {
  return brandingOf(agencyIdOf(agency) ?? agencyIdOf((await cookies()).get(AGENCY_COOKIE)?.value));
}

/** The id of the signed-in person's own agency (for the cookie), or null when HRIS has sent no brand. */
export async function currentAgency(token: string, clientId: string): Promise<string | null> {
  try {
    const { data } = await callApi<BrandingDto>("branding/current", { token, clientId });
    return agencyIdOf(data.agencyId);
  } catch {
    return null;
  }
}
