import { logoResponse } from "@onepunch/client-core/server/branding";

export const GET = async (_request: Request, { params }: { params: Promise<{ companyId: string }> }) => logoResponse((await params).companyId);
