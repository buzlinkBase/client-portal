import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { RatingsView } from "./ratings-view";

export default async function RatingsPage() {
  await requireUser(P.ratingsSubmit);
  return <RatingsView />;
}
