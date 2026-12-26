import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { BillingView } from "./billing-view";

export default async function BillingPage() {
  const me = await requireUser(P.invoicesView);
  return <BillingView me={me} />;
}
