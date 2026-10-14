"use client";

import { MailOutlined, PlusOutlined } from "@ant-design/icons";
import { App, Button, Checkbox, Dropdown, Form, Input, Modal, Select, Table, Tag } from "antd";
import { useMemo, useState } from "react";
import { P, can } from "@/lib/permissions";
import {
  useAssignRoles,
  useAssignSites,
  useInviteUser,
  useResendInvite,
  useResetAccess,
  useRevokeInvite,
  useRoles,
  useSetActive,
  useSetAdmin,
  useSites,
  useUsers,
} from "@/lib/queries";
import type { PortalUser, SessionUser } from "@/lib/types";

interface InviteForm {
  email: string;
  fullName: string;
  roleIds: string[];
  siteIds: string[];
  makeClientAdmin: boolean;
}

export function UsersView({ me }: { me: SessionUser }) {
  const { message, modal } = App.useApp();
  const users = useUsers();
  const roles = useRoles();
  const sites = useSites();
  const invite = useInviteUser();
  const assignRoles = useAssignRoles();
  const assignSites = useAssignSites();
  const setActive = useSetActive();
  const setAdmin = useSetAdmin();
  const resend = useResendInvite();
  const revoke = useRevokeInvite();
  const reset = useResetAccess();

  const [inviteOpen, setInviteOpen] = useState(false);
  const [editing, setEditing] = useState<PortalUser | null>(null);
  const [inviteForm] = Form.useForm<InviteForm>();
  const [editForm] = Form.useForm<{ roleIds: string[]; siteIds: string[] }>();

  const roleOptions = useMemo(() => (roles.data ?? []).map((r) => ({ value: r.id, label: r.name })), [roles.data]);
  const siteOptions = useMemo(() => (sites.data ?? []).map((s) => ({ value: s.id, label: `${s.code} — ${s.name}` })), [sites.data]);
  const roleName = (id: string) => roles.data?.find((r) => r.id === id)?.name ?? "—";
  const siteName = (id: string) => sites.data?.find((s) => s.id === id)?.code ?? "—";

  const canInvite = can(me, P.usersInvite);
  const canAssign = can(me, P.usersAssignRoles);
  const canManage = can(me, P.usersManage);

  const run = async (action: Promise<unknown>, success: string) => {
    try {
      await action;
      message.success(success);
    } catch (e) {
      message.error(e instanceof Error ? e.message : "The request failed.");
    }
  };

  async function submitInvite(values: InviteForm) {
    await run(
      invite.mutateAsync({
        email: values.email,
        fullName: values.fullName,
        roleIds: values.roleIds ?? [],
        siteIds: values.siteIds ?? [],
        makeClientAdmin: !!values.makeClientAdmin,
      }),
      "Invitation sent.",
    );
    setInviteOpen(false);
    inviteForm.resetFields();
  }

  async function submitEdit(values: { roleIds: string[]; siteIds: string[] }) {
    if (!editing) return;
    const id = editing.id;
    if (canAssign) {
      await run(assignRoles.mutateAsync({ id, roleIds: values.roleIds ?? [] }), "Roles updated.");
      await run(assignSites.mutateAsync({ id, siteIds: values.siteIds ?? [] }), "Sites updated.");
    }
    setEditing(null);
  }

  function confirm(title: string, content: string, onOk: () => Promise<unknown>, success: string) {
    modal.confirm({ title, content, onOk: () => run(onOk(), success) });
  }

  const actionsFor = (u: PortalUser) => {
    const isSelf = u.id === me.id;
    const items = [];
    if (u.invitePending) {
      if (canInvite) {
        items.push({ key: "resend", label: "Resend invitation", onClick: () => run(resend.mutateAsync(u.id), "Invitation resent.") });
        items.push({
          key: "revoke",
          label: "Revoke invitation",
          danger: true,
          onClick: () => confirm("Revoke invitation?", `${u.email} will no longer be able to join.`, () => revoke.mutateAsync(u.id), "Invitation revoked."),
        });
      }
      return items;
    }
    if (canManage && !isSelf) {
      items.push({
        key: "active",
        label: u.isActive ? "Deactivate" : "Reactivate",
        danger: u.isActive,
        onClick: () => run(setActive.mutateAsync({ id: u.id, active: !u.isActive }), u.isActive ? "User deactivated." : "User reactivated."),
      });
      items.push({
        key: "reset",
        label: "Send password reset",
        onClick: () => run(reset.mutateAsync(u.id), "Reset link sent."),
      });
    }
    if (me.isClientAdmin && !isSelf) {
      items.push({
        key: "admin",
        label: u.isClientAdmin ? "Remove admin rights" : "Make Client Admin",
        onClick: () => run(setAdmin.mutateAsync({ id: u.id, isClientAdmin: !u.isClientAdmin }), "Admin rights updated."),
      });
    }
    return items;
  };

  return (
    <div className="rounded-xl bg-white p-4 sm:p-6">
      <div className="mb-4 flex flex-wrap items-center justify-between gap-2">
        <h1 className="m-0 text-xl font-semibold">Users</h1>
        {canInvite ? (
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setInviteOpen(true)}>
            Invite user
          </Button>
        ) : null}
      </div>

      <Table<PortalUser>
        rowKey="id"
        loading={users.isLoading}
        dataSource={users.data ?? []}
        pagination={{ pageSize: 20, hideOnSinglePage: true }}
        scroll={{ x: "max-content" }}
        columns={[
          {
            title: "Name",
            render: (_, u) => (
              <div>
                <div className="font-medium">{u.fullName}</div>
                <div className="text-xs text-gray-500">{u.email}</div>
              </div>
            ),
          },
          {
            title: "Status",
            render: (_, u) =>
              u.invitePending ? <Tag icon={<MailOutlined />}>Invited</Tag> : u.isActive ? <Tag color="green">Active</Tag> : <Tag>Inactive</Tag>,
          },
          {
            title: "Roles",
            render: (_, u) =>
              u.isClientAdmin ? (
                <Tag color="gold">Client Admin</Tag>
              ) : (
                u.roleIds.map((id) => <Tag key={id}>{roleName(id)}</Tag>)
              ),
          },
          { title: "Sites", render: (_, u) => (u.isClientAdmin ? "All" : u.siteIds.map((id) => <Tag key={id}>{siteName(id)}</Tag>)) },
          {
            title: "",
            align: "right",
            render: (_, u) => {
              const menu = actionsFor(u);
              return (
                <div className="flex justify-end gap-2">
                  {canAssign && !u.isClientAdmin && u.id !== me.id ? (
                    <Button
                      size="small"
                      onClick={() => {
                        setEditing(u);
                        editForm.setFieldsValue({ roleIds: u.roleIds, siteIds: u.siteIds });
                      }}
                    >
                      Roles &amp; sites
                    </Button>
                  ) : null}
                  {menu.length > 0 ? (
                    <Dropdown menu={{ items: menu }} trigger={["click"]}>
                      <Button size="small">More</Button>
                    </Dropdown>
                  ) : null}
                </div>
              );
            },
          },
        ]}
      />

      <Modal title="Invite user" open={inviteOpen} onCancel={() => setInviteOpen(false)} onOk={() => inviteForm.submit()} okText="Send invitation" confirmLoading={invite.isPending} destroyOnHidden>
        <Form form={inviteForm} layout="vertical" onFinish={submitInvite} requiredMark={false} initialValues={{ roleIds: [], siteIds: [], makeClientAdmin: false }}>
          <Form.Item label="Full name" name="fullName" rules={[{ required: true, message: "Enter a name." }]}>
            <Input />
          </Form.Item>
          <Form.Item label="Email" name="email" rules={[{ required: true, type: "email", message: "Enter a valid email." }]}>
            <Input />
          </Form.Item>
          {canAssign ? (
            <>
              <Form.Item label="Roles" name="roleIds">
                <Select mode="multiple" options={roleOptions} placeholder="Choose roles" />
              </Form.Item>
              <Form.Item label="Sites they can review" name="siteIds" extra="They will only see time records of these sites.">
                <Select mode="multiple" options={siteOptions} placeholder="Choose sites" />
              </Form.Item>
            </>
          ) : null}
          {me.isClientAdmin ? (
            <Form.Item name="makeClientAdmin" valuePropName="checked">
              <Checkbox>Make this person a Client Admin</Checkbox>
            </Form.Item>
          ) : null}
        </Form>
      </Modal>

      <Modal
        title={editing ? `Roles & sites — ${editing.fullName}` : ""}
        open={!!editing}
        onCancel={() => setEditing(null)}
        onOk={() => editForm.submit()}
        confirmLoading={assignRoles.isPending || assignSites.isPending}
        destroyOnHidden
      >
        <Form form={editForm} layout="vertical" onFinish={submitEdit}>
          <Form.Item label="Roles" name="roleIds">
            <Select mode="multiple" options={roleOptions} placeholder="Choose roles" />
          </Form.Item>
          <Form.Item label="Sites they can review" name="siteIds">
            <Select mode="multiple" options={siteOptions} placeholder="Choose sites" />
          </Form.Item>
        </Form>
      </Modal>
    </div>
  );
}
