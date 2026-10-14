import { AuthCard } from "@/components/auth-card";
import { ResetForm } from "./reset-form";

export default async function ResetPasswordPage({ searchParams }: { searchParams: Promise<{ token?: string; email?: string }> }) {
  const { token, email } = await searchParams;
  return (
    <AuthCard title="Choose a new password" subtitle="Pick a password you have not used before.">
      <ResetForm token={token ?? ""} email={email ?? ""} />
    </AuthCard>
  );
}
