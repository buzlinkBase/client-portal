"use client";

import { AntdRegistry } from "@ant-design/nextjs-registry";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { App as AntApp, ConfigProvider } from "antd";
import { useState, type ReactNode } from "react";
import { HttpError } from "@/lib/http";

// Same brand teal as the HRIS app.
const BRAND = "#1DA081";

export function Providers({ children }: { children: ReactNode }) {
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
      <ConfigProvider theme={{ token: { colorPrimary: BRAND, borderRadius: 8, colorBgLayout: "#f4f7f6" } }}>
        <AntApp>
          <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
        </AntApp>
      </ConfigProvider>
    </AntdRegistry>
  );
}
