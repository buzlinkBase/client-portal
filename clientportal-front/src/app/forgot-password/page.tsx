import { AuthCard } from "@/components/auth-card";
import { agencyIdOf, signedOutBranding } from "@/server/branding";
import { ForgotForm } from "./forgot-form";

export default async function ForgotPasswordPage({ searchParams }: { searchParams: Promise<{ agency?: string }> }) {
  const { agency } = await searchParams;
  const branding = await signedOutBranding(agency);
  return (
    <AuthCard title="Reset your password" subtitle="We'll email you a link to set a new one." branding={branding}>
      <ForgotForm agency={agencyIdOf(agency)} />
    </AuthCard>
  );
}
