// infra/setup/new-env.sh and new-env.ps1 (D-49; ADR 0018 "Review of 4.2", H1, S-L2, C-L2): both scripts, run for real on a copy of the
// repository's .env.example in a temporary folder. They must behave the same, so every case runs for both.
import { spawnSync } from "node:child_process";
import { chmodSync, cpSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { afterEach, describe, expect, it } from "vitest";

const repo = fileURLToPath(new URL("../..", import.meta.url));
const windows = process.platform === "win32";

function find(candidates: string[], probe: string[]): string | null {
  for (const candidate of candidates) {
    const result = spawnSync(candidate, probe, { encoding: "utf8" });
    if (!result.error && result.status === 0) return candidate;
  }
  return null;
}

// On Windows a bare "bash" may be WSL's launcher: Git's own is what the install guide means.
const bash = find([...(windows ? ["C:/Program Files/Git/bin/bash.exe"] : []), "bash"], ["-c", "command -v openssl"]);
const pwsh = find(["pwsh"], ["-NoProfile", "-Command", "exit 0"]);

type Script = { name: string; available: boolean; run(root: string, dev: boolean): { status: number | null; output: string } };

const scripts: Script[] = [
  {
    name: "new-env.sh",
    available: bash !== null,
    run(root, dev) {
      const r = spawnSync(bash!, [join(root, "infra/setup/new-env.sh").replace(/\\/g, "/"), ...(dev ? ["--dev"] : [])], {
        encoding: "utf8",
      });
      return { status: r.status, output: `${r.stdout}${r.stderr}` };
    },
  },
  {
    name: "new-env.ps1",
    available: pwsh !== null,
    run(root, dev) {
      const args = ["-NoProfile", "-File", join(root, "infra/setup/new-env.ps1"), ...(dev ? ["-Developer"] : [])];
      const r = spawnSync(pwsh!, args, { encoding: "utf8" });
      return { status: r.status, output: `${r.stdout}${r.stderr}` };
    },
  },
];

const GENERATED = [
  "POSTGRES_PASSWORD",
  "KEYCLOAK_ADMIN_PASSWORD",
  "KEYCLOAK_DB_PASSWORD",
  "SONSTELLATION_SETUP_CLIENT_SECRET",
  "SONSTELLATION_INVITATIONS_CLIENT_SECRET",
  "AUTH_SECRET",
  "AUTH_KEYCLOAK_SECRET",
  "DataProtection__CertificatePassword",
  "E2E_ADMIN_PASSWORD",
];

// A developer's .env as the README's "Local start" leaves it: comments, a blank line, a line that is no assignment, a key the example
// does not know, a value with "=" in it, an empty value — and no SONSTELLATION_ENVIRONMENT, no COMPOSE_PROFILES.
const DEV_LINES = [
  "# my local stack — do not touch",
  "POSTGRES_USER=dev",
  "POSTGRES_PASSWORD=dev-password=with=equals",
  "POSTGRES_DB=dev",
  "",
  "this line is not an assignment",
  "KEYCLOAK_ADMIN=admin",
  "KEYCLOAK_ADMIN_PASSWORD=dev-admin",
  "KEYCLOAK_DB_PASSWORD=dev-kc",
  "AUTH_SECRET=",
  "AUTH_KEYCLOAK_SECRET=dev-client",
  "MY_OWN_KEY=kept   # with a trailing comment",
  "E2E_ADMIN_PASSWORD=dev-e2e",
];

const roots: string[] = [];

function tree(env?: string): string {
  const root = mkdtempSync(join(tmpdir(), "sonst-new-env-"));
  roots.push(root);
  mkdirSync(join(root, "infra/setup"), { recursive: true });
  for (const file of ["new-env.sh", "new-env.ps1"]) cpSync(join(repo, "infra/setup", file), join(root, "infra/setup", file));
  cpSync(join(repo, ".env.example"), join(root, ".env.example"));
  if (env !== undefined) writeFileSync(join(root, ".env"), env);
  return root;
}

const read = (root: string) => readFileSync(join(root, ".env"), "utf8");
const backups = (root: string) => readdirSync(root).filter((f) => f.startsWith(".env.backup-"));
const pfx = (root: string) => join(root, "infra/secrets/data-protection.pfx");

function values(text: string): Map<string, string> {
  const map = new Map<string, string>();
  for (const line of text.split(/\r?\n/)) {
    const i = line.indexOf("=");
    if (i > 0 && !line.startsWith("#")) map.set(line.slice(0, i), line.slice(i + 1));
  }
  return map;
}

afterEach(() => {
  for (const root of roots.splice(0)) rmSync(root, { recursive: true, force: true });
});

describe.each(scripts)("$name", (script) => {
  const test = script.available ? it : it.skip;
  const TIMEOUT = 180_000;

  test(
    "a new installation gets every secret, the self-hosted defaults and the certificate; a second run changes nothing",
    () => {
      const root = tree();
      const first = script.run(root, false);
      expect(first.output).toContain("Done.");
      expect(first.status).toBe(0);

      const env = values(read(root));
      for (const key of GENERATED) expect(env.get(key), key).toMatch(/^[A-Za-z0-9]{48}$/);
      expect(new Set(GENERATED.map((k) => env.get(k))).size).toBe(GENERATED.length);
      expect(env.get("SONSTELLATION_ENVIRONMENT")).toBe("Production");
      expect(env.get("COMPOSE_PROFILES")).toBe("app,worker");
      expect(env.get("SONSTELLATION_BIND_ADDRESS")).toBe("127.0.0.1");
      expect(statSync(pfx(root)).size).toBeGreaterThan(1000);
      for (const key of GENERATED) expect(first.output).not.toContain(env.get(key)!);
      expect(read(root)).not.toContain("\r");

      const before = read(root);
      const certificate = readFileSync(pfx(root));
      const second = script.run(root, false);
      expect(second.status).toBe(0);
      expect(read(root)).toBe(before);
      expect(readFileSync(pfx(root)).equals(certificate)).toBe(true);
      expect(backups(root)).toEqual([]);
    },
    TIMEOUT,
  );

  test.each([
    ["LF", "\n"],
    ["CRLF", "\r\n"],
  ])(
    "H1: an existing developer .env (%s) stays a developer's: no Production, no profiles, every line kept, a backup made",
    (_name, eol) => {
      const original = DEV_LINES.join(eol) + eol;
      const root = tree(original);
      const first = script.run(root, false);
      expect(first.status, first.output).toBe(0);

      const text = read(root);
      const env = values(text);
      expect(env.get("SONSTELLATION_ENVIRONMENT") ?? "").toBe("");
      expect(env.get("COMPOSE_PROFILES") ?? "").toBe("");
      expect(first.output).toMatch(/COMPOSE_PROFILES/); // says what it left alone, and how to opt in

      // Every line of the original is still there, in order and byte for byte — except the one empty value that was filled in place.
      const kept = DEV_LINES.filter((l) => l !== "AUTH_SECRET=");
      const lines = text.split(eol);
      let at = -1;
      for (const line of kept) {
        const found = lines.indexOf(line, at + 1);
        expect(found, `line kept: ${line}`).toBeGreaterThan(at);
        at = found;
      }
      expect(lines.slice(0, DEV_LINES.length).map((l) => (l.startsWith("AUTH_SECRET=") ? "AUTH_SECRET=" : l))).toEqual(DEV_LINES);
      if (eol === "\r\n")
        expect(text.replace(/\r\n/g, "")).not.toMatch(/[\r\n]/); // one kind of line ending throughout
      else expect(text).not.toContain("\r");

      expect(env.get("POSTGRES_PASSWORD")).toBe("dev-password=with=equals");
      expect(env.get("AUTH_SECRET")).toMatch(/^[A-Za-z0-9]{48}$/);
      expect(env.get("SONSTELLATION_SETUP_CLIENT_SECRET")).toMatch(/^[A-Za-z0-9]{48}$/);
      expect(env.get("SONSTELLATION_INVITATIONS_CLIENT_SECRET")).toMatch(/^[A-Za-z0-9]{48}$/);
      expect(env.get("SONSTELLATION_INVITATIONS_CLIENT_SECRET")).not.toBe(env.get("SONSTELLATION_SETUP_CLIENT_SECRET"));
      expect(env.get("DataProtection__CertificatePassword")).toMatch(/^[A-Za-z0-9]{48}$/);
      expect(text.match(/^AUTH_SECRET=/gm)).toHaveLength(1);
      expect(first.output).not.toContain(env.get("AUTH_SECRET")!);
      expect(first.output).not.toContain("dev-password");

      const saved = backups(root);
      expect(saved).toHaveLength(1);
      expect(saved[0]).toMatch(/^\.env\.backup-\d{8}-\d{6}$/);
      expect(readFileSync(join(root, saved[0]!), "utf8")).toBe(original);

      const second = script.run(root, false);
      expect(second.status).toBe(0);
      expect(read(root)).toBe(text);
      expect(backups(root)).toEqual(saved);
    },
    TIMEOUT,
  );

  test(
    "the developer switch adds only the secrets of the setup and the invitations client: no other key, no certificate",
    () => {
      const original = DEV_LINES.join("\n") + "\n";
      const root = tree(original);
      const first = script.run(root, true);
      expect(first.status, first.output).toBe(0);

      const text = read(root);
      expect(text.startsWith(original)).toBe(true);
      const added = text
        .slice(original.length)
        .split("\n")
        .filter((l) => l !== "" && !l.startsWith("#"));
      expect(added).toHaveLength(2);
      expect(added[0]).toMatch(/^SONSTELLATION_SETUP_CLIENT_SECRET=[A-Za-z0-9]{48}$/);
      expect(added[1]).toMatch(/^SONSTELLATION_INVITATIONS_CLIENT_SECRET=[A-Za-z0-9]{48}$/);
      for (const line of added) expect(first.output).not.toContain(line.split("=")[1]!);
      expect(existsSync(pfx(root))).toBe(false);
      expect(backups(root)).toHaveLength(1);

      const second = script.run(root, true);
      expect(second.status).toBe(0);
      expect(read(root)).toBe(text);
      expect(backups(root)).toHaveLength(1);
    },
    TIMEOUT,
  );

  test(
    "the developer switch without a .env starts one from the example with only those two secrets",
    () => {
      const root = tree();
      expect(script.run(root, true).status).toBe(0);
      const env = values(read(root));
      const developer = ["SONSTELLATION_SETUP_CLIENT_SECRET", "SONSTELLATION_INVITATIONS_CLIENT_SECRET"];
      for (const key of developer) expect(env.get(key), key).toMatch(/^[A-Za-z0-9]{48}$/);
      for (const key of GENERATED.filter((k) => !developer.includes(k))) expect(env.get(key), key).toBe("");
      expect(env.get("SONSTELLATION_ENVIRONMENT")).toBe("");
      expect(env.get("COMPOSE_PROFILES")).toBe("");
      expect(existsSync(pfx(root))).toBe(false);
    },
    TIMEOUT,
  );

  test(
    "C-L2: a certificate without the .env that holds its password is refused with instructions, and nothing is written",
    () => {
      const root = tree();
      mkdirSync(join(root, "infra/secrets"), { recursive: true });
      writeFileSync(pfx(root), "an earlier certificate");
      const result = script.run(root, false);
      expect(result.status).not.toBe(0);
      expect(result.output).toContain("data-protection.pfx");
      expect(result.output).toMatch(/backup/i);
      expect(existsSync(join(root, ".env"))).toBe(false);
      expect(readFileSync(pfx(root), "utf8")).toBe("an earlier certificate");
    },
    TIMEOUT,
  );

  test(
    "C-L2: a secrets folder that cannot be written is said so, before .env is touched",
    () => {
      const root = tree();
      writeFileSync(join(root, "infra/secrets"), "a file where the folder should be");
      const result = script.run(root, false);
      expect(result.status).not.toBe(0);
      expect(result.output).toContain("infra/secrets");
      expect(existsSync(join(root, ".env"))).toBe(false);
    },
    TIMEOUT,
  );

  test(
    "S-L2: .env and its backup are the owner's alone",
    () => {
      const root = tree(DEV_LINES.join("\n") + "\n");
      if (!windows) chmodSync(join(root, ".env"), 0o644);
      expect(script.run(root, false).status).toBe(0);
      const files = [".env", backups(root)[0]!].map((f) => join(root, f));
      if (windows) {
        // Owner-only also for the certificate here: Docker Desktop reads bind mounts as the signed-in user.
        for (const file of [...files, pfx(root)]) {
          const acl = spawnSync(
            "pwsh",
            ["-NoProfile", "-Command", '$a = Get-Acl -LiteralPath $env:SONST_ACL_FILE; "$($a.AreAccessRulesProtected) $($a.Access.Count)"'],
            { encoding: "utf8", env: { ...process.env, SONST_ACL_FILE: file } },
          );
          expect(acl.stdout.trim(), file).toBe("True 1");
        }
      } else {
        for (const file of files) expect(statSync(file).mode & 0o777, file).toBe(0o600);
        // The containers run as another user and must read the (password-protected) certificate.
        expect(statSync(pfx(root)).mode & 0o777).toBe(0o644);
      }
    },
    TIMEOUT,
  );
});

describe("new-env: both scripts are there to be tested", () => {
  it.runIf(process.env.CI)("CI has bash with openssl, and PowerShell", () => {
    expect({ bash: bash !== null, pwsh: pwsh !== null }).toEqual({ bash: true, pwsh: true });
  });
});
