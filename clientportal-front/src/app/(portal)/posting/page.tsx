import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { PostingView } from "./posting-view";

export default async function PostingPage() {
  const me = await requireUser(P.timeLogsView);
  return <PostingView me={me} />;
}
