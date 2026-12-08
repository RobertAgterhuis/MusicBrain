// infra/setup/break-glass.sh and break-glass.ps1 (D-51, docs/install.md): how the inner script reaches bash in the Keycloak container.
// Found by the clean-install rehearsal (slice 4.6): PowerShell ends what it pipes to a program with its own CRLF, so the container's bash
// met a line holding only a carriage return after the work was done, answered 127, and the script reported "Keycloak refused" although
// the account had been made. Both scripts run here for real against a stand-in `docker` that keeps what arrives on its standard input —
// what `docker compose … exec -T … keycloak bash -s` would run. (Git's bash on Windows forgives a carriage return, so running the input
// would prove nothing: the bytes are judged as Linux bash reads them.)
import { spawnSync } from "node:child_process";
import { chmodSync, cpSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { delimiter, join } from "node:path";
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
const bash = find([...(windows ? ["C:/Program Files/Git/bin/bash.exe"] : []), "bash"], ["-c", "exit 0"]);
const pwsh = find(["pwsh"], ["-NoProfile", "-Command", "exit 0"]);

const roots: string[] = [];
afterEach(() => {
  for (const root of roots.splice(0)) rmSync(root, { recursive: true, force: true });
});

const INNER = readFileSync(join(repo, "infra/setup/break-glass-inner.sh"), "utf8");

/** A copy of the scripts and a stand-in docker that stores its standard input and ends with the given exit code. */
function stage(exitCode: number): { root: string; env: NodeJS.ProcessEnv; captured: () => string } {
  const root = mkdtempSync(join(tmpdir(), "break-glass-"));
  roots.push(root);
  mkdirSync(join(root, "infra/setup"), { recursive: true });
  for (const name of ["break-glass.sh", "break-glass.ps1", "break-glass-inner.sh"]) {
    cpSync(join(repo, "infra/setup", name), join(root, "infra/setup", name));
  }
  writeFileSync(
    join(root, ".env"),
    "# test\nKEYCLOAK_ADMIN=bootstrap\nKEYCLOAK_ADMIN_PASSWORD=not-a-secret\nE2E_ADMIN_PASSWORD=not-a-secret-either\n",
  );
  const bin = join(root, "bin");
  mkdirSync(bin);
  const capture = join(root, "captured.sh").replace(/\\/g, "/");
  writeFileSync(join(bin, "docker"), `#!/bin/sh\ncat > "${capture}"\nexit ${exitCode}\n`);
  chmodSync(join(bin, "docker"), 0o755);
  if (windows) writeFileSync(join(bin, "docker.cmd"), `@"${bash!.replace(/\//g, "\\")}" "%~dp0docker"\r\n@exit /b %ERRORLEVEL%\r\n`);
  const path = `${bin}${delimiter}${process.env.PATH ?? ""}`;
  return { root, env: { ...process.env, PATH: path, Path: path }, captured: () => readFileSync(capture, "utf8") };
}

/** The lines Linux bash would run: none may carry a carriage return, which bash takes as part of a command. */
function carriageReturns(script: string): string[] {
  return script.split("\n").filter((line) => line.includes("\r") && !line.startsWith("#"));
}

describe("break-glass scripts hand the inner script to the container's bash intact", () => {
  it.skipIf(pwsh === null || bash === null)("break-glass.ps1 pipes the inner script without a carriage return bash would run", () => {
    const { root, env, captured } = stage(0);
    const r = spawnSync(pwsh!, ["-NoProfile", "-File", join(root, "infra/setup/break-glass.ps1")], { encoding: "utf8", env });
    expect(`${r.stdout}${r.stderr}`).not.toContain("Keycloak refused");
    expect(r.status).toBe(0);
    expect(captured().startsWith(INNER)).toBe(true);
    expect(carriageReturns(captured())).toEqual([]);
  });

  it.skipIf(pwsh === null || bash === null)("break-glass.ps1 still reports a refusal", () => {
    const { root, env } = stage(3);
    const r = spawnSync(pwsh!, ["-NoProfile", "-File", join(root, "infra/setup/break-glass.ps1")], { encoding: "utf8", env });
    expect(`${r.stdout}${r.stderr}`).toContain("Keycloak refused (exit 3)");
    expect(r.status).not.toBe(0);
  });

  it.skipIf(bash === null)("break-glass.sh pipes the inner script as it is", () => {
    const { root, env, captured } = stage(0);
    const r = spawnSync(bash!, [join(root, "infra/setup/break-glass.sh").replace(/\\/g, "/")], { encoding: "utf8", env });
    expect(r.status).toBe(0);
    expect(captured()).toBe(INNER);
  });
});
