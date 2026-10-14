import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { P, can } from "@/lib/permissions";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { InvoiceDetailView } from "./invoice-detail-view";

export default async function InvoicePage({ params }: { params: Promise<{ id: string }> }) {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !can(session.user, P.invoicesView)) redirect("/");
  const { id } = await params;
  return (
    <InvoiceDetailView
      id={id}
      canDownload={can(session.user, P.invoicesDownload)}
      canPay={can(session.user, P.paymentsSubmitProof)}
      canDispute={can(session.user, P.disputesCreate)}
    />
  );
}
