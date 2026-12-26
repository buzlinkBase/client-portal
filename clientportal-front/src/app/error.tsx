"use client";

import { Button, Result } from "antd";

/** The portal's service can't be reached while a page is being made. */
export default function PortalError({ reset }: { reset: () => void }) {
  return (
    <Result
      status="warning"
      title="The Client Portal can't be loaded right now"
      subTitle="Try again in a moment."
      extra={
        <Button type="primary" onClick={reset}>
          Try again
        </Button>
      }
    />
  );
}
