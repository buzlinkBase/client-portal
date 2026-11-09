import { NextResponse, type NextRequest } from "next/server";
import { proxyCsv, type CsvExport } from "@/server/csv-download";

/** The exports the browser may ask for by name. Anything else is a 404, so the route can't be used to reach other API paths. */
const EXPORTS: Record<string, CsvExport> = {
  headcount: { apiPath: "dtr/headcount/export.csv", params: ["from", "to", "siteId", "postId"], fallbackName: "headcount.csv" },
  documents: { apiPath: "vault/documents/export.csv", params: [], fallbackName: "guard-documents.csv" },
  manpower: { apiPath: "manpower/export.csv", params: ["status"], fallbackName: "manpower-requests.csv" },
};

export async function GET(request: NextRequest, { params }: { params: Promise<{ name: string }> }) {
  const { name } = await params;
  const target = Object.hasOwn(EXPORTS, name) ? EXPORTS[name] : undefined;
  if (!target) return NextResponse.json({ message: "Not found." }, { status: 404 });
  return proxyCsv(request, target);
}
