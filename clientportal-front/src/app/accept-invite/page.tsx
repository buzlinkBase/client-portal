import Link from "next/link";
import { AuthCard } from "@/components/auth-card";
import type { InvitePreview } from "@/lib/types";
import { ApiError, callApi } from "@/server/api-client";
import { signedOutBranding } from "@/server/branding";
import { AcceptInviteForm } from "./accept-invite-form";

type Outcome = { kind: "preview"; preview: InvitePreview } | { kind: "invalid" } | { kind: "unavailable" };

/** What the link is for, before asking for anything. A link that doesn't exist or has run out is "invalid". */
async function load(token: string): Promise<Outcome> {
  if (!token) return { kind: "invalid" };
  try {
    const { data } = await callApi<InvitePreview>(`auth/invite-preview?token=${encodeURIComponent(token)}`);
    return data.valid ? { kind: "preview", preview: data } : { kind: "invalid" };
  } catch (error) {
    return error instanceof ApiError && error.status < 500 ? { kind: "invalid" } : { kind: "unavailable" };
  }
}

export default async function AcceptInvitePage({ searchParams }: { searchParams: Promise<{ token?: string; agency?: string }> }) {
  const { token, agency } = await searchParams;
  const branding = await signedOutBranding(agency);
  const outcome = await load(token ?? "");

  if (outcome.kind === "invalid") {
    return (
      <AuthCard title="This link can't be used" subtitle="It has expired, was already used, or was replaced by a newer invitation." branding={branding}>
        <p className="m-0 text-sm text-gray-600">Ask the person who invited you to send it again, then open the new link from your email.</p>
        <div className="mt-4 text-center text-sm">
          <Link href="/login">Go to sign in</Link>
        </div>
      </AuthCard>
    );
  }

  if (outcome.kind === "unavailable") {
    // The preview couldn't be fetched (the portal service is busy); the form still works from the token alone.
    return (
      <AuthCard title="Set your password" subtitle="Choose a password to finish setting up your account." branding={branding}>
        <AcceptInviteForm token={token ?? ""} preview={null} />
      </AuthCard>
    );
  }

  const { preview } = outcome;
  return preview.accountExists ? (
    <AuthCard title={`Join ${preview.clientName}`} subtitle={`${preview.email} already has an account, so there is no password to set.`} branding={branding}>
      <AcceptInviteForm token={token ?? ""} preview={preview} />
    </AuthCard>
  ) : (
    <AuthCard title="Set your password" subtitle={`Choose a password to join ${preview.clientName}${preview.companyName ? ` (${preview.companyName})` : ""} as ${preview.email}.`} branding={branding}>
      <AcceptInviteForm token={token ?? ""} preview={preview} />
    </AuthCard>
  );
}
