"use client";

import { Alert, Button, Form, Input } from "antd";
import Link from "next/link";
import { useState } from "react";
import { auth } from "@/lib/http";

const MIN_LENGTH = 10;

export function ResetForm({ token, email }: { token: string; email: string }) {
  const [done, setDone] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  if (!token || !email) return <Alert type="error" showIcon title="This link is incomplete. Open it again from your email." />;

  async function submit(values: { password: string }) {
    setBusy(true);
    setError(null);
    try {
      await auth("reset-password", { method: "POST", json: { email, token, newPassword: values.password } });
      setDone(true);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Could not reset your password.");
    } finally {
      setBusy(false);
    }
  }

  if (done) {
    return (
      <div>
        <Alert type="success" showIcon title="Your password has been changed. Sign in with the new one." />
        <div className="mt-4 text-center text-sm">
          <Link href="/login">Go to sign in</Link>
        </div>
      </div>
    );
  }

  return (
    <Form layout="vertical" onFinish={submit} requiredMark={false}>
      {error ? <Alert type="error" title={error} showIcon className="mb-4" /> : null}
      <Form.Item
        label="New password"
        name="password"
        extra={`At least ${MIN_LENGTH} characters with a letter and a number.`}
        rules={[
          { required: true, message: "Choose a password." },
          { min: MIN_LENGTH, message: `Use at least ${MIN_LENGTH} characters.` },
          { pattern: /^(?=.*[A-Za-z])(?=.*\d).+$/, message: "Include a letter and a number." },
        ]}
      >
        <Input.Password autoComplete="new-password" />
      </Form.Item>
      <Form.Item
        label="Confirm password"
        name="confirm"
        dependencies={["password"]}
        rules={[
          { required: true, message: "Confirm your password." },
          ({ getFieldValue }) => ({
            validator: (_, value) => (!value || getFieldValue("password") === value ? Promise.resolve() : Promise.reject(new Error("Passwords do not match."))),
          }),
        ]}
      >
        <Input.Password autoComplete="new-password" />
      </Form.Item>
      <Button type="primary" htmlType="submit" block loading={busy}>
        Change password
      </Button>
      <div className="mt-4 text-center text-sm">
        <Link href="/login">Back to sign in</Link>
      </div>
    </Form>
  );
}
