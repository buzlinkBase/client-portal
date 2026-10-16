import type { Metadata } from "next";
import { cookies } from "next/headers";
import type { ReactNode } from "react";
import { Providers } from "@/components/providers";
import { THEME_COOKIE, themeOf } from "@/lib/theme";
import "./globals.css";

export const metadata: Metadata = {
  title: "Client Portal",
  description: "Review time records, invoices and payments.",
  robots: { index: false, follow: false },
};

export default async function RootLayout({ children }: { children: ReactNode }) {
  // The person's chosen theme, from its cookie, so the very first paint is already in it.
  const theme = themeOf((await cookies()).get(THEME_COOKIE)?.value);
  return (
    <html lang="en" data-theme={theme.id} data-mode={theme.mode}>
      <body>
        <Providers theme={theme.id}>{children}</Providers>
      </body>
    </html>
  );
}
