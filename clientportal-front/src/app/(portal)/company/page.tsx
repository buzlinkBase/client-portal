import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { CompanyView } from "./company-view";

export default async function CompanyPage() {
  await requireUser(P.vaultView);
  return <CompanyView />;
}
