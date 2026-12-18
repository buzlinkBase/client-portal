import { AuthCard } from "@/components/auth-card";
import { signedOutBranding } from "@/server/branding";
import { ResetForm } from "./reset-form";

export default async function ResetPasswordPage({ searchParams }: { searchParams: Promise<{ token?: string; email?: string; agency?: string }> }) {
  const { token, email, agency } = await searchParams;
  const branding = await signedOutBranding(agency);
  return (
    <AuthCard title="Choose a new password" subtitle="Pick a password you have not used before." branding={branding}>
      <ResetForm token={token ?? ""} email={email ?? ""} />
    </AuthCard>
  );
}
