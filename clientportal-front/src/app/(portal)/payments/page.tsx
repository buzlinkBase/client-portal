import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { P, can } from "@/lib/permissions";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { PaymentsView } from "./payments-view";

export default async function PaymentsPage({ searchParams }: { searchParams: Promise<{ invoice?: string }> }) {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !can(session.user, P.paymentsView)) redirect("/");
  const { invoice } = await searchParams;
  return <PaymentsView canSubmit={can(session.user, P.paymentsSubmitProof)} invoiceId={invoice} />;
}
