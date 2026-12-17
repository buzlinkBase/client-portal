"use client";

import { MailOutlined, MoreOutlined, PlusOutlined, SearchOutlined, TeamOutlined } from "@ant-design/icons";
import { App, Button, Checkbox, Dropdown, Form, Input, Modal, Segmented, Select, Table, Tag } from "antd";
import { useMemo, useState } from "react";
import { PageHeader } from "@/components/page-header";
import { RowAction } from "@/components/row-action";
import { P, can } from "@/lib/permissions";
import {
  useAssignRoles,
  useAssignSites,
  useInviteUser,
  useRemoveUser,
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

type StatusFilter = "all" | "active" | "invited" | "inactive";

const statusOf = (u: PortalUser): Exclude<StatusFilter, "all"> => (u.invitePending ? "invited" : u.isActive ? "active" : "inactive");

const lastSeen = (iso: string | null) =>
  iso ? new Date(iso).toLocaleDateString(undefined, { year: "numeric", month: "short", day: "numeric" }) : "Never";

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
  const remove = useRemoveUser();

  const [search, setSearch] = useState("");
  const [status, setStatus] = useState<StatusFilter>("all");
  const [inviteOpen, setInviteOpen] = useState(false);
  const [editing, setEditing] = useState<PortalUser | null>(null);
  const [inviteForm] = Form.useForm<InviteForm>();
  const [editForm] = Form.useForm<{ roleIds: string[]; siteIds: string[] }>();

  const roleOptions = useMemo(() => (roles.data ?? []).map((r) => ({ value: r.id, label: r.name })), [roles.data]);
  const siteOptions = useMemo(() => (sites.data ?? []).map((s) => ({ value: s.id, label: `${s.code} — ${s.name}` })), [sites.data]);
  const roleName = (id: string) => roles.data?.find((r) => r.id === id)?.name ?? "—";
  const siteName = (id: string) => sites.data?.find((s) => s.id === id)?.code ?? "—";

  const all = useMemo(() => users.data ?? [], [users.data]);
  const counts = useMemo(() => {
    const c = { all: all.length, active: 0, invited: 0, inactive: 0 };
    for (const u of all) c[statusOf(u)]++;
    return c;
  }, [all]);
  const shown = useMemo(() => {
    const needle = search.trim().toLowerCase();
    return all.filter((u) => (status === "all" || statusOf(u) === status) && (!needle || u.fullName.toLowerCase().includes(needle) || u.email.toLowerCase().includes(needle)));
  }, [all, search, status]);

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
      await run(assignSites.mutateAsync({ id, siteIds: values.siteIds ?? [] }), "Properties updated.");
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
        label: "Reset password",
        onClick: () =>
          confirm("Reset password?", `${u.email} will get an email with a link to choose a new password.`, () => reset.mutateAsync(u.id), "Reset link sent."),
      });
    }
    if (me.isClientAdmin && !isSelf) {
      items.push({
        key: "admin",
        label: u.isClientAdmin ? "Remove admin rights" : "Make Client Admin",
        onClick: () => run(setAdmin.mutateAsync({ id: u.id, isClientAdmin: !u.isClientAdmin }), "Admin rights updated."),
      });
    }
    if (canManage && !isSelf) {
      items.push({ type: "divider" as const, key: "d" });
      items.push({
        key: "remove",
        label: "Remove from client",
        danger: true,
        onClick: () =>
          confirm(
            "Remove this user?",
            `${u.fullName} will lose access to this client's portal straight away. Their past activity stays on record. You can invite them again later.`,
            () => remove.mutateAsync(u.id),
            "User removed.",
          ),
      });
    }
    return items;
  };

  return (
    <div className="cp-card p-4 sm:p-6">
      <PageHeader
        title="Users"
        description="The people of your company who can sign in, and the properties each one sees."
        actions={
          <>
            {canInvite ? (
              <Button type="primary" icon={<PlusOutlined />} onClick={() => setInviteOpen(true)}>
                Invite user
              </Button>
            ) : null}
          </>
        }
      />

      <div className="mb-4 flex flex-wrap items-center gap-3">
        <Input
          allowClear
          className="w-full sm:w-72"
          prefix={<SearchOutlined />}
          placeholder="Search name or email"
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        <Segmented<StatusFilter>
          value={status}
          onChange={setStatus}
          options={[
            { value: "all", label: `All ${counts.all}` },
            { value: "active", label: `Active ${counts.active}` },
            { value: "invited", label: `Invited ${counts.invited}` },
            { value: "inactive", label: `Inactive ${counts.inactive}` },
          ]}
        />
      </div>

      <Table<PortalUser>
        rowKey="id"
        loading={users.isLoading}
        dataSource={shown}
        locale={{ emptyText: all.length === 0 ? "No users yet." : "No users match your search." }}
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
          { title: "Properties", render: (_, u) => (u.isClientAdmin ? "All" : u.siteIds.map((id) => <Tag key={id}>{siteName(id)}</Tag>)) },
          { title: "Last sign-in", render: (_, u) => (u.invitePending ? <span className="text-gray-400">—</span> : lastSeen(u.lastLoginAt)) },
          {
            title: "Actions",
            align: "right",
            render: (_, u) => {
              const menu = actionsFor(u);
              return (
                <div className="flex justify-end gap-2">
                  {canAssign && !u.isClientAdmin && u.id !== me.id ? (
                    <RowAction
                      title="Roles & properties"
                      icon={<TeamOutlined />}
                      onClick={() => {
                        setEditing(u);
                        editForm.setFieldsValue({ roleIds: u.roleIds, siteIds: u.siteIds });
                      }}
                    />
                  ) : null}
                  {menu.length > 0 ? (
                    <Dropdown menu={{ items: menu }} trigger={["click"]}>
                      <Button type="text" size="small" aria-label="More actions" icon={<MoreOutlined />} />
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
              <Form.Item label="Properties they can review" name="siteIds" extra="They will only see time records of these properties.">
                <Select mode="multiple" options={siteOptions} placeholder="Choose properties" />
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
        title={editing ? `Roles & properties — ${editing.fullName}` : ""}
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
          <Form.Item label="Properties they can review" name="siteIds">
            <Select mode="multiple" options={siteOptions} placeholder="Choose properties" />
          </Form.Item>
        </Form>
      </Modal>
    </div>
  );
}
