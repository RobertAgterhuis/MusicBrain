// ADR 0004 / D-29: the sealed session cookie, the open-redirect guard and the token-to-session mapping. Security-sensitive code of our own.
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { EncryptJWT, SignJWT } from "jose";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
  ADMIN_ROLE,
  CHUNK_SIZE,
  chunkNames,
  deriveKey,
  fromChunks,
  MAX_CHUNKS,
  rolesOf,
  safeReturnTo,
  seal,
  toChunks,
  unseal,
} from "@/lib/auth/seal";
import {
  accessToken,
  authEnv,
  isAdmin,
  loginCookie,
  needsRefresh,
  readSession,
  REFRESH_MARGIN_SECONDS,
  refreshOrKeep,
  sessionCookie,
  sessionFrom,
  writeSession,
  type AuthEnv,
  type Session,
} from "@/lib/auth/session";

const SECRET = "x".repeat(32);

describe("sealed cookies", () => {
  it("round-trips a payload and refuses it after expiry", async () => {
    const key = await deriveKey(SECRET, "session-v1");
    const now = Date.UTC(2026, 11, 5, 12);
    const sealed = await seal({ sub: "s-1" }, key, 60, now);

    expect(await unseal<{ sub: string }>(sealed, key, now + 59_000)).toMatchObject({ sub: "s-1" });
    expect(await unseal(sealed, key, now + 61_000)).toBeNull();
    expect(sealed).not.toContain("s-1");
  });

  it("refuses tampering, another purpose and another secret", async () => {
    const key = await deriveKey(SECRET, "session-v1");
    const sealed = await seal({ roles: ["sonstellation-admin"] }, key, 60);
    const flipped = sealed.slice(0, -2) + (sealed.endsWith("A") ? "BA" : "AA");

    expect(await unseal(flipped, key)).toBeNull();
    expect(await unseal(sealed, await deriveKey(SECRET, "login-v1"))).toBeNull();
    expect(await unseal(sealed, await deriveKey("y".repeat(32), "session-v1"))).toBeNull();
    expect(await unseal("not-a-jwe", key)).toBeNull();
    expect(await unseal(undefined, key)).toBeNull();
  });

  it("refuses a payload without expiry only if it cannot be decrypted, and a signed (unencrypted) token always", async () => {
    const key = await deriveKey(SECRET, "session-v1");
    const unsigned = await new SignJWT({ sub: "x" }).setProtectedHeader({ alg: "HS256" }).sign(key);
    expect(await unseal(unsigned, key)).toBeNull();
    const noExp = await new EncryptJWT({ sub: "x" }).setProtectedHeader({ alg: "dir", enc: "A256GCM" }).encrypt(key);
    expect(await unseal(noExp, key)).toMatchObject({ sub: "x" });
  });

  it("needs a secret of at least 32 characters", async () => {
    await expect(deriveKey("short", "session-v1")).rejects.toThrow(/AUTH_SECRET/);
    await expect(deriveKey("", "session-v1")).rejects.toThrow(/AUTH_SECRET/);
  });

  it("splits long values over numbered cookies and joins them back, stopping at the first gap", () => {
    const value = "a".repeat(CHUNK_SIZE * 2 + 5);
    const parts = toChunks("s", value);
    const jar = new Map(parts);

    expect(parts.map(([n]) => n)).toEqual(["s.0", "s.1", "s.2"]);
    expect(fromChunks("s", (n) => jar.get(n))).toBe(value);
    jar.delete("s.1");
    expect(fromChunks("s", (n) => jar.get(n))).toBe("a".repeat(CHUNK_SIZE));
    expect(fromChunks("none", () => undefined)).toBeUndefined();
    expect(() => toChunks("s", "a".repeat(CHUNK_SIZE * MAX_CHUNKS + 1))).toThrow(/too large/);
    expect(chunkNames("s")).toHaveLength(MAX_CHUNKS);
  });
});

describe("returnTo guard (open redirect)", () => {
  it.each([
    ["/en/admin", "/en/admin"],
    ["/nl/admin?tab=keys", "/nl/admin?tab=keys"],
    ["/en/../admin", "/admin"],
  ])("keeps the site path %s", (raw, expected) => expect(safeReturnTo(raw, "/")).toBe(expected));

  it.each([
    "https://evil.example/",
    "//evil.example/",
    String.raw`/\evil.example/`,
    String.raw`\\evil.example`,
    "javascript:alert(1)",
    "/en/\u0000admin",
    "/en/admin\r\nLocation: https://evil.example",
    "",
    null,
    undefined,
    "/" + "a".repeat(600),
    // Security review H-1: paths that only become protocol-relative after normalisation.
    "/.//evil.example",
    "/..//evil.example",
    "/a/..//evil.example",
    "/%2e//evil.example",
  ])("falls back for %j", (raw) => expect(safeReturnTo(raw, "/fallback")).toBe("/fallback"));
});

describe("session", () => {
  const base: Session = {
    sub: "s-1",
    name: "maintainer",
    roles: [ADMIN_ROLE],
    accessToken: "at",
    accessExpiresAt: 1_000,
    refreshToken: "rt",
    idToken: "it",
  };

  it("reads roles only from a roles array of strings", () => {
    expect(rolesOf({ roles: ["a", 1, "b"] })).toEqual(["a", "b"]);
    expect(rolesOf({ roles: "sonstellation-admin" })).toEqual([]);
    expect(rolesOf({})).toEqual([]);
    expect(isAdmin(base)).toBe(true);
    expect(isAdmin({ ...base, roles: ["offline_access"] })).toBe(false);
    expect(isAdmin(null)).toBe(false);
  });

  it("hands out the access token only while it is valid and refreshes a margin before expiry", () => {
    expect(accessToken(base, 999_000)).toBe("at");
    expect(accessToken(base, 1_000_000)).toBeNull();
    expect(accessToken(null)).toBeNull();
    expect(needsRefresh(base, (1_000 - REFRESH_MARGIN_SECONDS - 1) * 1000)).toBe(false);
    expect(needsRefresh(base, (1_000 - REFRESH_MARGIN_SECONDS) * 1000)).toBe(true);
  });

  it("writes the session sealed and chunked, reads it back, and clears every chunk on sign-out", async () => {
    const env = { secret: SECRET, publicUrl: new URL("http://localhost:3000") } as Parameters<typeof writeSession>[1];
    const jar = new Map<string, { value: string; maxAge: number; httpOnly: boolean; sameSite: string; secure: boolean }>();
    const writer = {
      set: (name: string, value: string, o: { maxAge: number; httpOnly: boolean; sameSite: string; secure: boolean }) =>
        jar.set(name, { value, ...o }),
    };
    const reader = { get: (name: string) => (jar.get(name)?.value ? { value: jar.get(name)!.value } : undefined) };
    const big = { ...base, accessToken: "t".repeat(5_000), accessExpiresAt: Math.floor(Date.now() / 1000) + 300 };

    await writeSession(writer, env, big);
    expect(await readSession(reader, env)).toMatchObject({ sub: "s-1", accessToken: big.accessToken });
    expect(jar.get("sst_session.0")).toMatchObject({ httpOnly: true, sameSite: "lax", secure: false });
    expect([...jar.values()].some((c) => c.value.includes("maintainer"))).toBe(false);

    await writeSession(writer, env, null);
    expect(chunkNames("sst_session").every((n) => jar.get(n)?.value === "" && jar.get(n)?.maxAge === 0)).toBe(true);
    expect(await readSession(reader, env)).toBeNull();
  });

  it("maps a token response: roles from the access token, name from the ID token, earlier tokens kept on refresh", () => {
    const payload = (claims: object) => `h.${Buffer.from(JSON.stringify(claims)).toString("base64url")}.s`;
    const tokens = {
      access_token: payload({ sub: "s-1", exp: 2_000, roles: ["sonstellation-admin"] }),
      token_type: "bearer",
      expires_in: 300,
      claims: () => ({ sub: "s-1", preferred_username: "maintainer" }),
    } as unknown as Parameters<typeof sessionFrom>[0];

    expect(sessionFrom(tokens, base)).toEqual({ ...base, accessToken: tokens.access_token, accessExpiresAt: 2_000 });
    const noSub = { ...tokens, access_token: payload({ exp: 2_000 }), claims: () => undefined } as unknown as Parameters<
      typeof sessionFrom
    >[0];
    expect(() => sessionFrom(noSub)).toThrow(/subject/);
  });
});

describe("refresh and configuration (security review M-2, L-2)", () => {
  const session: Session = {
    sub: "s-1",
    name: null,
    roles: [],
    accessToken: "at",
    accessExpiresAt: 1_000,
    refreshToken: "rt",
    idToken: null,
  };

  it("keeps a still-valid session when a refresh is refused, and ends an expired one", async () => {
    const refused = async () => null;
    const renewed = async (s: Session) => ({ ...s, accessToken: "new" });
    expect(await refreshOrKeep(session, 999_000, refused)).toBe(session);
    expect(await refreshOrKeep(session, 1_000_000, refused)).toBeNull();
    expect(await refreshOrKeep(session, 1_000_000, renewed)).toMatchObject({ accessToken: "new" });
  });

  it("uses __Host- cookie names on https only", () => {
    const https = { publicUrl: new URL("https://sonstellation.example") } as AuthEnv;
    const http = { publicUrl: new URL("http://localhost:3000") } as AuthEnv;
    expect(sessionCookie(https)).toBe("__Host-sst_session");
    expect(loginCookie(https)).toBe("__Host-sst_login");
    expect(sessionCookie(http)).toBe("sst_session");
    expect(loginCookie(http)).toBe("sst_login");
  });

  describe("authEnv", () => {
    afterEach(() => vi.unstubAllEnvs());
    const stub = (url: string) => {
      vi.stubEnv("AUTH_URL", url);
      vi.stubEnv("AUTH_SECRET", SECRET);
      vi.stubEnv("AUTH_KEYCLOAK_ID", "sonstellation-web");
      vi.stubEnv("AUTH_KEYCLOAK_SECRET", "s");
      vi.stubEnv("AUTH_KEYCLOAK_ISSUER", "http://localhost:8081/realms/sonstellation");
    };

    it("refuses a public http AUTH_URL and accepts https or localhost", () => {
      stub("http://sonstellation.example");
      expect(() => authEnv()).toThrow(/https/);
      stub("https://sonstellation.example");
      expect(authEnv()?.publicUrl.host).toBe("sonstellation.example");
      stub("http://localhost:3000");
      expect(authEnv()?.publicUrl.port).toBe("3000");
    });

    it("is null when any AUTH_* value is missing", () => {
      stub("http://localhost:3000");
      vi.stubEnv("AUTH_KEYCLOAK_ID", "");
      expect(authEnv()).toBeNull();
    });
  });
});

describe("page paths in the proxy (security review M-1)", () => {
  // Since D-58 the proxy's matcher takes every path (test/wall.test.ts); next-intl and the setup gate still handle pages only, by the
  // pattern that used to be the matcher. The test reads it from the source as written.
  it("are locale pages, not API routes, Next internals or files", () => {
    const source = readFileSync(fileURLToPath(new URL("../src/proxy.ts", import.meta.url)), "utf8");
    const literal = /const PAGE_PATH = (\/.+\/);/.exec(source)?.[1];
    const pattern = new RegExp(literal!.slice(1, -1));
    const matches = (path: string) => pattern.test(path);
    expect(["/", "/en", "/en/admin", "/nl/admin", "/en/artist/c8f5272e-8a94-4807-9099-70181e92fc46"].every(matches)).toBe(true);
    expect(["/api/auth/login", "/_next/static/x.js", "/favicon.ico", "/en/robots.txt"].some(matches)).toBe(false);
  });
});
