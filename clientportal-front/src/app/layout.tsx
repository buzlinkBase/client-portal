import type { Metadata } from "next";
import { Poppins } from "next/font/google";
import { cookies } from "next/headers";
import type { ReactNode } from "react";
import { Providers } from "@/components/providers";
import { THEME_COOKIE, themeOf } from "@onepunch/client-core/theme/theme";
import "./globals.css";

// The HRIS's typeface, downloaded at build and served by the portal itself.
const poppins = Poppins({ subsets: ["latin"], weight: ["400", "500", "600", "700"], variable: "--font-poppins", display: "swap" });

export const metadata: Metadata = {
  title: "Client Portal",
  description: "Review time records and service updates.",
  robots: { index: false, follow: false },
};

export default async function RootLayout({ children }: { children: ReactNode }) {
  // The person's chosen theme, from its cookie, so the very first paint is already in it.
  const theme = themeOf((await cookies()).get(THEME_COOKIE)?.value);
  return (
    <html lang="en" data-theme={theme.id} data-mode={theme.mode} className={poppins.variable}>
      <body>
        <Providers theme={theme.id}>{children}</Providers>
      </body>
    </html>
  );
}
