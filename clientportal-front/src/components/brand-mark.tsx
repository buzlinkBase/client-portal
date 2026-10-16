import type { BrandingView } from "@/lib/types";
import { Logo } from "./logo";

/** The agency's logo when it has one, otherwise the portal's own mark. Size it with a Tailwind class, e.g. `className="size-10"`. */
export function BrandMark({ branding, className = "size-10" }: { branding?: BrandingView | null; className?: string }) {
  if (!branding?.logoUrl) return <Logo className={className} />;
  return <img src={branding.logoUrl} alt={branding.name} className={`${className} rounded-md bg-white object-contain`} />;
}
