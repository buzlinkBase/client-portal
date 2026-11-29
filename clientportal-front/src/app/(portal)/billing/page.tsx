import { Empty } from "antd";
import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { SESSION_COOKIE, openSession } from "@/server/session";

// Navigation placeholder: billing management is not built yet.
export default async function BillingPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !session.user.isClientAdmin) redirect("/");
  return (
    <div className="flex min-h-64 items-center justify-center">
      <Empty description="Billing management is coming soon." />
    </div>
  );
}
