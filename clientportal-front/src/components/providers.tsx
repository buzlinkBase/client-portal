"use client";

import { AntdRegistry } from "@ant-design/nextjs-registry";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { App as AntApp } from "antd";
import { useState, type ReactNode } from "react";
import { HttpError } from "@onepunch/client-core/browser/shell-client";
import type { ThemeId } from "@onepunch/client-core/theme/theme";
import { ThemeProvider } from "@onepunch/client-ui/theme/theme-provider";

export function Providers({ children, theme }: { children: ReactNode; theme: ThemeId }) {
  const [queryClient] = useState(
    () =>
      new QueryClient({
        defaultOptions: {
          queries: {
            staleTime: 15_000,
            refetchOnWindowFocus: false,
            // Permission and auth errors won't fix themselves on retry.
            retry: (count, error) => !(error instanceof HttpError && error.status >= 400 && error.status < 500) && count < 1,
          },
        },
      }),
  );

  return (
    <AntdRegistry>
      <ThemeProvider initial={theme}>
        <AntApp>
          <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
        </AntApp>
      </ThemeProvider>
    </AntdRegistry>
  );
}
