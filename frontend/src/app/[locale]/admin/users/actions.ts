"use server";

// D-60 (ADR 0021): the server actions of the screen "Users and rights". As on the admin screen: Next.js accepts a server action only
// from this site's own pages (it compares Origin with Host), the session cookie is SameSite=Lax, and the proxy's wall and access gate
// run before the action. Each action refreshes the session if needed, calls the API with the caller's own token — the API checks the
// right and the guards — and answers with a status.
//
// A temporary password travels only in an action's answer, into the state of the page that asked: never into a URL, a cookie, a log,
// a trace attribute or the page's cached data.
import { revalidatePath } from "next/cache";
import { cookies, headers } from "next/headers";
import { adminApi } from "@/lib/admin-server";
import { accessToken, authEnv, needsRefresh, readSession, refreshOrKeep, writeSession } from "@/lib/auth/session";
import { clientIpHeader } from "@/lib/client-ip";
import { invalidFields, isRole, typedAddress, USER_ID, userRefusal, type UserRefusal } from "@/lib/users";

export type InviteState =
  | { status: "idle" }
  /** `temporaryPassword` is null when the sign-in provider invites people itself, or an existing account was linked. */
  | { status: "invited"; email: string; temporaryPassword: string | null }
  | { status: "refused"; reason: UserRefusal; fields: string[]; email: string; role: string };

export type RowState =
  | { status: "idle" }
  | { status: "done"; what: "role" | "disabled" | "enabled" | "removed" }
  | { status: "password"; temporaryPassword: string | null }
  | { status: "refused"; what: "role" | "status" | "remove" | "password"; reason: UserRefusal };

async function token(): Promise<string | null> {
  const env = authEnv();
  if (!env) return null;
  const jar = await cookies();
  let session = await readSession(jar, env);
  if (session && needsRefresh(session)) {
    session = await refreshOrKeep(session);
    await writeSession(jar, env, session);
  }
  return accessToken(session);
}

async function api(bearer: string) {
  return adminApi(bearer, clientIpHeader(await headers()));
}

const text = (form: FormData, name: string): string => {
  const value = form.get(name);
  return typeof value === "string" ? value.trim() : "";
};

function changed(): void {
  revalidatePath("/[locale]/admin/users", "page");
  revalidatePath("/[locale]/admin", "page");
}

/** Invite somebody: an address and a role. The API judges the address; here only "nothing usable was typed" is caught first. */
export async function inviteUser(_previous: InviteState, form: FormData): Promise<InviteState> {
  const typed = text(form, "email").slice(0, 320);
  const role = text(form, "role");
  const refused = (reason: UserRefusal, fields: string[] = []): InviteState => ({ status: "refused", reason, fields, email: typed, role });
  const email = typedAddress(typed);
  const local = [...(email === null ? ["email"] : []), ...(isRole(role) ? [] : ["role"])];
  if (email === null || !isRole(role)) return refused("invalid", local);
  const bearer = await token();
  if (!bearer) return refused("signedOut");
  const { data, error, response } = await (await api(bearer)).POST("/api/v1/admin/users", { body: { email, role } });
  changed();
  if (response.status === 201 && data) {
    return { status: "invited", email: data.user.email ?? email, temporaryPassword: data.temporaryPassword ?? null };
  }
  const reason = userRefusal(response.status, error);
  return refused(reason, reason === "invalid" ? invalidFields(error) : []);
}

function userId(form: FormData): string | null {
  const id = text(form, "id");
  return USER_ID.test(id) ? id : null;
}

export async function changeRole(_previous: RowState, form: FormData): Promise<RowState> {
  const id = userId(form);
  const role = text(form, "role");
  if (!id || !isRole(role)) return { status: "refused", what: "role", reason: "invalid" };
  const bearer = await token();
  if (!bearer) return { status: "refused", what: "role", reason: "signedOut" };
  const { error, response } = await (
    await api(bearer)
  ).PUT("/api/v1/admin/users/{userId}/role", { params: { path: { userId: id } }, body: { role } });
  changed();
  return response.ok ? { status: "done", what: "role" } : { status: "refused", what: "role", reason: userRefusal(response.status, error) };
}

export async function changeStatus(_previous: RowState, form: FormData): Promise<RowState> {
  const id = userId(form);
  const status = text(form, "status");
  if (!id || (status !== "active" && status !== "disabled")) return { status: "refused", what: "status", reason: "invalid" };
  const bearer = await token();
  if (!bearer) return { status: "refused", what: "status", reason: "signedOut" };
  const { error, response } = await (
    await api(bearer)
  ).PUT("/api/v1/admin/users/{userId}/status", { params: { path: { userId: id } }, body: { status } });
  changed();
  return response.ok
    ? { status: "done", what: status === "active" ? "enabled" : "disabled" }
    : { status: "refused", what: "status", reason: userRefusal(response.status, error) };
}

/** Remove an entry. The confirmation box is required: without it nothing is asked of the API. */
export async function removeUser(_previous: RowState, form: FormData): Promise<RowState> {
  const id = userId(form);
  if (!id || form.get("confirm") !== "on") return { status: "refused", what: "remove", reason: "invalid" };
  const bearer = await token();
  if (!bearer) return { status: "refused", what: "remove", reason: "signedOut" };
  const { error, response } = await (await api(bearer)).DELETE("/api/v1/admin/users/{userId}", { params: { path: { userId: id } } });
  changed();
  return response.ok
    ? { status: "done", what: "removed" }
    : { status: "refused", what: "remove", reason: userRefusal(response.status, error) };
}

/** A new temporary password for an invitation that was not used yet; the earlier one stops working. */
export async function reissuePassword(_previous: RowState, form: FormData): Promise<RowState> {
  const id = userId(form);
  if (!id) return { status: "refused", what: "password", reason: "invalid" };
  const bearer = await token();
  if (!bearer) return { status: "refused", what: "password", reason: "signedOut" };
  const { data, error, response } = await (
    await api(bearer)
  ).POST("/api/v1/admin/users/{userId}/password", { params: { path: { userId: id } } });
  changed();
  return response.ok && data
    ? { status: "password", temporaryPassword: data.temporaryPassword ?? null }
    : { status: "refused", what: "password", reason: userRefusal(response.status, error) };
}
