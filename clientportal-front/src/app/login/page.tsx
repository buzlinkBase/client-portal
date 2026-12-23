import { AuthCard } from "@/components/auth-card";
import { agencyIdOf, signedOutBranding } from "@/server/branding";
import { LoginForm } from "./login-form";

export default async function LoginPage({ searchParams }: { searchParams: Promise<{ reason?: string; agency?: string }> }) {
  const { reason, agency } = await searchParams;
  const branding = await signedOutBranding(agency);
  return (
    <AuthCard title="Welcome Back" subtitle="Sign in to review time records and service updates." branding={branding}>
      <LoginForm agency={agencyIdOf(agency)} agencySuspended={reason === "agency_suspended"} />
    </AuthCard>
  );
}
