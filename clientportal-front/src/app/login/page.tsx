import { cookies } from "next/headers";
import { AuthCard } from "@/components/auth-card";
import { AGENCY_COOKIE, agencyIdOf, brandingOf } from "@/server/branding";
import { LoginForm } from "./login-form";

export default async function LoginPage({ searchParams }: { searchParams: Promise<{ reason?: string; agency?: string }> }) {
  const { reason, agency } = await searchParams;
  // A link may name the agency (?agency=...); otherwise it is the one this browser last signed in to.
  const branding = await brandingOf(agencyIdOf(agency) ?? agencyIdOf((await cookies()).get(AGENCY_COOKIE)?.value));
  return (
    <AuthCard title="Client Portal" subtitle="Sign in to review time records, invoices and payments." branding={branding}>
      <LoginForm agencySuspended={reason === "agency_suspended"} />
    </AuthCard>
  );
}
