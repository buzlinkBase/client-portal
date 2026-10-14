import { AuthCard } from "@/components/auth-card";
import { AcceptInviteForm } from "./accept-invite-form";

export default async function AcceptInvitePage({ searchParams }: { searchParams: Promise<{ token?: string }> }) {
  const { token } = await searchParams;
  return (
    <AuthCard title="Set your password" subtitle="Choose a password to finish setting up your account.">
      <AcceptInviteForm token={token ?? ""} />
    </AuthCard>
  );
}
