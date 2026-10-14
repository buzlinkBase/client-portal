import { AuthCard } from "@/components/auth-card";
import { LoginForm } from "./login-form";

export default function LoginPage() {
  return (
    <AuthCard title="Client Portal" subtitle="Sign in to review time records, invoices and payments.">
      <LoginForm />
    </AuthCard>
  );
}
