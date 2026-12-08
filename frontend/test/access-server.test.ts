// D-60 / D-64: the web tier's question to the API "what does the user list give this token?" and how long an answer is remembered.
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { NO_ACCESS } from "@/lib/access";
import { ACCESS_MEMO_SECONDS, accessFor, resetAccessMemo } from "@/lib/access-server";

describe("accessFor", () => {
  const original = process.env.SONSTELLATION_API_URL;
  const api = vi.fn<(request: Request) => Promise<Response>>();
  const json = (body: unknown, status = 200) =>
    Promise.resolve(new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } }));
  const user = { hasAccess: true, role: "user", rights: ["use-app"] };

  beforeEach(() => {
    process.env.SONSTELLATION_API_URL = "http://api.test";
    resetAccessMemo();
    api.mockReset();
    vi.stubGlobal(
      "fetch",
      vi.fn((input: Request | string | URL, init?: RequestInit) =>
        api(input instanceof Request ? input : new Request(String(input), init)),
      ),
    );
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    process.env.SONSTELLATION_API_URL = original;
  });

  it("asks the API with the caller's token and the visitor's vouched address, and reads the answer", async () => {
    api.mockImplementation(() => json(user));

    await expect(accessFor("token-a", { "X-Forwarded-For": "203.0.113.7" })).resolves.toEqual(user);

    const request = api.mock.calls[0]![0];
    expect(request.url).toBe("http://api.test/api/v1/access");
    expect(request.headers.get("authorization")).toBe("Bearer token-a");
    expect(request.headers.get("x-forwarded-for")).toBe("203.0.113.7");
  });

  it(`remembers an answer for ${ACCESS_MEMO_SECONDS} seconds — also "no access" — and then asks again`, async () => {
    api.mockImplementation(() => json({ hasAccess: false, role: null, rights: [] }));
    const t0 = 1_000_000;

    await expect(accessFor("token-a", {}, { now: t0 })).resolves.toEqual(NO_ACCESS);
    await expect(accessFor("token-a", {}, { now: t0 + ACCESS_MEMO_SECONDS * 1000 - 1 })).resolves.toEqual(NO_ACCESS);
    expect(api).toHaveBeenCalledTimes(1);

    // Enabled meanwhile: seen once the answer has aged out.
    api.mockImplementation(() => json(user));
    await expect(accessFor("token-a", {}, { now: t0 + ACCESS_MEMO_SECONDS * 1000 })).resolves.toEqual(user);
    expect(api).toHaveBeenCalledTimes(2);
  });

  it("makes one request for a burst of calls with the same token", async () => {
    let release: (value: Response) => void = () => {};
    api.mockImplementation(() => new Promise<Response>((resolve) => (release = resolve)));

    const burst = [accessFor("token-a"), accessFor("token-a"), accessFor("token-a")];
    release(await json(user));

    await expect(Promise.all(burst)).resolves.toEqual([user, user, user]);
    expect(api).toHaveBeenCalledTimes(1);
  });

  it("never carries an answer from one token to another: a new sign-in or a refreshed token asks again", async () => {
    api.mockImplementation((request) =>
      json(request.headers.get("authorization") === "Bearer token-a" ? user : { hasAccess: false, role: null, rights: [] }),
    );

    await expect(accessFor("token-a")).resolves.toEqual(user);
    await expect(accessFor("token-b")).resolves.toEqual(NO_ACCESS);
    expect(api).toHaveBeenCalledTimes(2);
  });

  it("asks now when told to, whatever is remembered, and remembers the new answer", async () => {
    api.mockImplementation(() => json(user));
    await accessFor("token-a");

    api.mockImplementation(() => json({ hasAccess: false, role: null, rights: [] }));
    await expect(accessFor("token-a", {}, { fresh: true })).resolves.toEqual(NO_ACCESS);
    await expect(accessFor("token-a")).resolves.toEqual(NO_ACCESS);
    expect(api).toHaveBeenCalledTimes(2);
  });

  it("is no answer, and keeps nothing, when the API is unset, down, failing or answers nonsense", async () => {
    for (const answer of [
      () => json({ title: "Unavailable" }, 503),
      () => json({ title: "Too many requests" }, 429),
      () => json({ hasAccess: "yes" }),
      () => Promise.reject(new TypeError("fetch failed")),
    ]) {
      api.mockImplementation(answer);
      await expect(accessFor("token-a")).resolves.toBeNull();
    }
    expect(api).toHaveBeenCalledTimes(4);

    delete process.env.SONSTELLATION_API_URL;
    await expect(accessFor("token-a")).resolves.toBeNull();
    expect(api).toHaveBeenCalledTimes(4);
  });

  it("treats a token the API refuses (401) as no access — the page with the sign-out button, not a loop — and asks again next time", async () => {
    api.mockImplementation(() => json({ title: "Unauthorized" }, 401));

    await expect(accessFor("token-a")).resolves.toEqual(NO_ACCESS);
    await expect(accessFor("token-a")).resolves.toEqual(NO_ACCESS);
    expect(api).toHaveBeenCalledTimes(2);
  });
});
