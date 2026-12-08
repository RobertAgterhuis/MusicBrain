// D-58 / ADR 0004 amendment "Sign-in wall": the proxy keeps the session fresh for every request behind the wall. With refresh-token
// rotation (the realm revokes a used refresh token) two requests refreshing at once would sign the visitor out — a page fires several BFF
// calls and prefetches in parallel. So one process refreshes once per refresh token and every request that still carries the old cookie
// gets the same new session.
import { beforeEach, describe, expect, it, vi } from "vitest";
import { refreshResult, REFRESH_MARGIN_SECONDS, type RefreshResult, type Session } from "@/lib/auth/session";
import { resetSessionUpkeep, SHARED_REFRESH_SECONDS, upkeep } from "@/lib/auth/upkeep";

const T0 = 1_000_000_000_000;
const seconds = (n: number) => T0 + n * 1000;
const session = (over: Partial<Session> = {}): Session => ({
  sub: "s-1",
  name: "maintainer",
  roles: [],
  accessToken: "at-0",
  accessExpiresAt: T0 / 1000 + 300,
  refreshToken: "rt-0",
  idToken: "it",
  ...over,
});
/** A session whose access token has `left` seconds to live at T0. */
const aging = (left: number, over: Partial<Session> = {}) => session({ accessExpiresAt: T0 / 1000 + left, ...over });
const renewedFrom = (s: Session, now: number): Session => ({
  ...s,
  accessToken: "at-1",
  refreshToken: "rt-1",
  accessExpiresAt: now / 1000 + 300,
});

beforeEach(() => resetSessionUpkeep());

describe("upkeep", () => {
  it("leaves a session alone while its access token is outside the refresh margin", async () => {
    const refresh = vi.fn();
    const s = aging(REFRESH_MARGIN_SECONDS + 1);
    expect(await upkeep(s, T0, refresh)).toEqual({ session: s, write: "none" });
    expect(refresh).not.toHaveBeenCalled();
  });

  it("refreshes inside the margin and says the cookie must be written", async () => {
    const s = aging(REFRESH_MARGIN_SECONDS);
    const refresh = vi.fn(async (old: Session): Promise<RefreshResult> => ({ kind: "ok", session: renewedFrom(old, T0) }));
    const result = await upkeep(s, T0, refresh);
    expect(result.write).toBe("new");
    expect(result.session).toMatchObject({ accessToken: "at-1", refreshToken: "rt-1" });
    expect(refresh).toHaveBeenCalledTimes(1);
  });

  it("refreshes once for requests that arrive together with the same refresh token (rotation: the second would be refused)", async () => {
    let release!: () => void;
    const gate = new Promise<void>((resolve) => (release = resolve));
    const refresh = vi.fn(async (old: Session): Promise<RefreshResult> => {
      await gate;
      return { kind: "ok", session: renewedFrom(old, T0) };
    });
    const all = Promise.all([upkeep(aging(30), T0, refresh), upkeep(aging(30), T0, refresh), upkeep(aging(-5), seconds(1), refresh)]);
    release();
    const results = await all;
    expect(refresh).toHaveBeenCalledTimes(1);
    for (const r of results) expect(r).toMatchObject({ write: "new", session: { accessToken: "at-1" } });
  });

  it("gives a request that still carries the old cookie the session already refreshed, for as long as the old token could be in use", async () => {
    const refresh = vi.fn(async (old: Session): Promise<RefreshResult> => ({ kind: "ok", session: renewedFrom(old, T0) }));
    await upkeep(aging(30), T0, refresh);
    const late = await upkeep(aging(30), seconds(SHARED_REFRESH_SECONDS - 1), refresh);
    expect(late).toMatchObject({ write: "new", session: { accessToken: "at-1" } });
    expect(refresh).toHaveBeenCalledTimes(1);

    // Afterwards the old refresh token is asked again (and the provider refuses it: the old access token has expired by then).
    expect(SHARED_REFRESH_SECONDS).toBeGreaterThanOrEqual(REFRESH_MARGIN_SECONDS);
    const refused = vi.fn(async (): Promise<RefreshResult> => ({ kind: "refused" }));
    expect(await upkeep(aging(30), seconds(SHARED_REFRESH_SECONDS + 1), refused)).toEqual({ session: null, write: "clear" });
    expect(refused).toHaveBeenCalledTimes(1);
  });

  it("never hands out a remembered session that needs a refresh itself", async () => {
    // A realm with very short access tokens: the refreshed session is itself inside the margin ten seconds later.
    const short = vi.fn(async (old: Session): Promise<RefreshResult> => ({
      kind: "ok",
      session: { ...renewedFrom(old, T0), accessExpiresAt: T0 / 1000 + REFRESH_MARGIN_SECONDS + 10 },
    }));
    await upkeep(aging(30), T0, short);
    const again = vi.fn(async (): Promise<RefreshResult> => ({ kind: "refused" }));
    const result = await upkeep(aging(30), seconds(11), again);
    expect(again).toHaveBeenCalledTimes(1);
    // The old access token is still valid: the request goes on with it (the browser has the newer cookie on its way).
    expect(result).toMatchObject({ write: "none", session: { accessToken: "at-0" } });
  });

  it("sessions with different refresh tokens never share an answer", async () => {
    const refresh = vi.fn(async (old: Session): Promise<RefreshResult> => ({
      kind: "ok",
      session: { ...renewedFrom(old, T0), sub: old.sub },
    }));
    const a = await upkeep(aging(30, { sub: "a", refreshToken: "rt-a" }), T0, refresh);
    const b = await upkeep(aging(30, { sub: "b", refreshToken: "rt-b" }), T0, refresh);
    expect(a.session?.sub).toBe("a");
    expect(b.session?.sub).toBe("b");
    expect(refresh).toHaveBeenCalledTimes(2);
  });

  describe("a refused refresh (the provider says the refresh token is no longer good)", () => {
    const refused = async (): Promise<RefreshResult> => ({ kind: "refused" });

    it("keeps the session while its access token is still valid: the winner's cookie may be on its way", async () => {
      const s = aging(20);
      expect(await upkeep(s, T0, refused)).toEqual({ session: s, write: "none" });
    });

    it("ends the session once the access token has expired, and clears the cookie", async () => {
      expect(await upkeep(aging(0), T0, refused)).toEqual({ session: null, write: "clear" });
      expect(await upkeep(aging(-600, { refreshToken: "rt-x" }), T0, refused)).toEqual({ session: null, write: "clear" });
    });

    it("is remembered: the provider is not asked again for the same token", async () => {
      const spy = vi.fn(refused);
      await upkeep(aging(-1), T0, spy);
      await upkeep(aging(-1), seconds(5), spy);
      expect(spy).toHaveBeenCalledTimes(1);
    });
  });

  describe("a refresh that could not be asked (the provider is away, slow or answers nonsense)", () => {
    const unavailable = async (): Promise<RefreshResult> => ({ kind: "unavailable" });

    it("keeps a still-valid session", async () => {
      const s = aging(20);
      expect(await upkeep(s, T0, unavailable)).toEqual({ session: s, write: "none" });
    });

    it("is no session once the access token has expired, but the cookie stays: the session may still be good when the provider is back", async () => {
      expect(await upkeep(aging(-1), T0, unavailable)).toEqual({ session: null, write: "none" });
    });

    it("is asked again by the next request, and the session lives on when the provider answers", async () => {
      const spy = vi.fn(unavailable);
      await upkeep(aging(-1), T0, spy);
      await upkeep(aging(-1), seconds(1), spy);
      expect(spy).toHaveBeenCalledTimes(2);
      const back = await upkeep(aging(-1), seconds(2), async (old) => ({ kind: "ok", session: renewedFrom(old, seconds(2)) }));
      expect(back).toMatchObject({ write: "new", session: { accessToken: "at-1" } });
    });
  });

  it("a session without a refresh token lasts as long as its access token", async () => {
    const refresh = vi.fn(async (): Promise<RefreshResult> => ({ kind: "refused" }));
    const s = aging(20, { refreshToken: null });
    expect(await upkeep(s, T0, refresh)).toEqual({ session: s, write: "none" });
    expect(await upkeep(aging(-1, { refreshToken: null }), T0, refresh)).toEqual({ session: null, write: "clear" });
  });

  it("remembers a bounded number of refreshes", async () => {
    const refresh = vi.fn(async (old: Session): Promise<RefreshResult> => ({ kind: "ok", session: renewedFrom(old, T0) }));
    for (let i = 0; i < 2100; i++) await upkeep(aging(30, { refreshToken: `rt-${i}` }), T0, refresh);
    expect(refresh).toHaveBeenCalledTimes(2100);
    // Beyond the bound a refresh still works; it is only not remembered.
    await upkeep(aging(30, { refreshToken: "rt-2099" }), seconds(1), refresh);
    expect(refresh).toHaveBeenCalledTimes(2101);
    // Entries leave when their time is up, making room again.
    await upkeep(aging(30, { refreshToken: "rt-new" }), seconds(SHARED_REFRESH_SECONDS + 1), refresh);
    await upkeep(aging(30, { refreshToken: "rt-new" }), seconds(SHARED_REFRESH_SECONDS + 2), refresh);
    expect(refresh).toHaveBeenCalledTimes(2102);
  });
});

describe("refreshResult", () => {
  const s = session();
  const tokens = { access_token: "x" } as never;

  it("is refused without a refresh token, without asking", async () => {
    const grant = vi.fn();
    expect(await refreshResult(session({ refreshToken: null }), grant)).toEqual({ kind: "refused" });
    expect(grant).not.toHaveBeenCalled();
  });

  it("is refused only when the provider says invalid_grant", async () => {
    const failing = (error: unknown) => async () => {
      throw error;
    };
    vi.spyOn(console, "warn").mockImplementation(() => {});
    expect(await refreshResult(s, failing({ name: "ResponseBodyError", error: "invalid_grant" }))).toEqual({ kind: "refused" });
    expect(await refreshResult(s, failing({ name: "ResponseBodyError", cause: { error: "invalid_grant" } }))).toEqual({ kind: "refused" });
    for (const error of [
      { name: "ResponseBodyError", error: "server_error" },
      { name: "ResponseBodyError", error: "temporarily_unavailable" },
      { name: "ResponseBodyError", error: "invalid_client" },
      new TypeError("fetch failed"),
      { name: "TimeoutError" },
      null,
    ]) {
      expect(await refreshResult(s, failing(error))).toEqual({ kind: "unavailable" });
    }
    vi.restoreAllMocks();
  });

  it("passes the refresh token to the provider and never logs a token", async () => {
    const warn = vi.spyOn(console, "warn").mockImplementation(() => {});
    const grant = vi.fn(async () => {
      throw { name: "ResponseBodyError", error: "invalid_grant", error_description: "Token rt-0 is not active" };
    });
    await refreshResult(s, grant);
    expect(grant).toHaveBeenCalledWith("rt-0");
    expect(JSON.stringify(warn.mock.calls)).not.toContain("rt-0");
    warn.mockRestore();
    void tokens;
  });
});
