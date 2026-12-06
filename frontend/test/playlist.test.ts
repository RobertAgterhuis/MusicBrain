import { describe, expect, it } from "vitest";
import { isPlaylistProvider, safePlaylistUrl } from "@/lib/playlist";

describe("playlist links (FR-095, NFR-05)", () => {
  it("accepts only https on the provider's canonical host", () => {
    expect(safePlaylistUrl("spotify", "https://open.spotify.com/artist/0123456789abcdefghijkl")).toBe(
      "https://open.spotify.com/artist/0123456789abcdefghijkl",
    );
    expect(safePlaylistUrl("deezer", "https://www.deezer.com/artist/42")).toBe("https://www.deezer.com/artist/42");
    expect(safePlaylistUrl("youtube", "https://www.youtube.com/channel/UCabc")).toBe("https://www.youtube.com/channel/UCabc");
  });

  it("refuses other hosts, schemes, credentials, ports and junk", () => {
    expect(safePlaylistUrl("spotify", "https://www.deezer.com/artist/42")).toBeNull();
    expect(safePlaylistUrl("spotify", "http://open.spotify.com/artist/x")).toBeNull();
    expect(safePlaylistUrl("spotify", "javascript:alert(1)")).toBeNull();
    expect(safePlaylistUrl("deezer", "https://user:pw@www.deezer.com/artist/42")).toBeNull();
    expect(safePlaylistUrl("deezer", "https://www.deezer.com:8443/artist/42")).toBeNull();
    expect(safePlaylistUrl("youtube", "not a url")).toBeNull();
  });

  it("knows the three providers only", () => {
    expect(isPlaylistProvider("spotify")).toBe(true);
    expect(isPlaylistProvider("apple")).toBe(false);
  });
});
