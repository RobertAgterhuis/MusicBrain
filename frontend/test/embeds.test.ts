// FR-041 / D-05: embed choice and URL safety.
import { describe, expect, it } from "vitest";
import { deezerEmbed, embedsFor, spotifyEmbed, youtubeEmbed } from "@/lib/embeds";

const kingsX = [
  { kind: "spotify", url: "https://open.spotify.com/artist/4yfmlkwNok40bbPFyLKmJ0" },
  { kind: "spotify", url: "https://open.spotify.com/artist/3tn79LMMIdIT1T0TXumjaH" },
  { kind: "deezer", url: "https://www.deezer.com/artist/15704" },
  { kind: "youtube", url: "https://www.youtube.com/channel/UCKPi0krtGBOdUP9iSIyaB4A" },
  { kind: "youtube", url: "https://music.youtube.com/channel/UC8sh_EbAtbYvJHLg302q1Tg" },
  { kind: "official", url: "https://www.kingsxrocks.com/" },
];

describe("embedsFor", () => {
  it("orders YouTube → Spotify → Deezer and picks the first valid URL per provider deterministically", () => {
    const embeds = embedsFor(kingsX);
    expect(embeds.map((e) => e.provider)).toEqual(["youtube", "spotify", "deezer"]);
    expect(embeds[0]?.src).toBe("https://www.youtube-nocookie.com/embed/videoseries?list=UU8sh_EbAtbYvJHLg302q1Tg");
    expect(embeds[1]?.src).toBe("https://open.spotify.com/embed/artist/3tn79LMMIdIT1T0TXumjaH");
    expect(embeds[2]?.src).toBe("https://widget.deezer.com/widget/dark/artist/15704/top_tracks");
    expect(embedsFor([...kingsX].reverse())).toEqual(embeds);
  });

  it("matches kinds case-insensitively", () => {
    expect(embedsFor([{ kind: "Deezer", url: "https://www.deezer.com/artist/15704" }])).toHaveLength(1);
  });

  it("gives nothing when no link has an embeddable shape", () => {
    expect(embedsFor([{ kind: "official", url: "https://example.org" }])).toEqual([]);
    expect(embedsFor([{ kind: "youtube", url: "https://www.youtube.com/user/kingsx" }])).toEqual([]);
  });
});

describe("provider parsers only accept the exact artist/channel shape", () => {
  it("rejects look-alike hosts, extra path segments and non-http schemes", () => {
    expect(spotifyEmbed("https://open.spotify.com.evil.test/artist/3tn79LMMIdIT1T0TXumjaH")).toBeNull();
    expect(spotifyEmbed("https://open.spotify.com/artist/3tn79LMMIdIT1T0TXumjaH/../../x")).toBeNull();
    expect(spotifyEmbed("https://open.spotify.com/intl-nl/artist/3tn79LMMIdIT1T0TXumjaH")).toBe(
      "https://open.spotify.com/embed/artist/3tn79LMMIdIT1T0TXumjaH",
    );
    expect(youtubeEmbed("javascript:alert(1)//youtube.com/channel/UCKPi0krtGBOdUP9iSIyaB4A")).toBeNull();
    expect(youtubeEmbed("https://www.youtube.com/channel/UCshort")).toBeNull();
    expect(deezerEmbed("https://www.deezer.com/en/artist/15704")).toBe("https://widget.deezer.com/widget/dark/artist/15704/top_tracks");
    expect(deezerEmbed("https://www.deezer.com/artist/15704?x=<script>")).toBe(
      "https://widget.deezer.com/widget/dark/artist/15704/top_tracks",
    );
    expect(deezerEmbed("https://www.deezer.com/artist/abc")).toBeNull();
  });
});
