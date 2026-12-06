"use client";
// FR-093: the artist page's sky with the signed-in visitor's own links drawn over it (aurora, dotted) when both ends are in view. The links
// are fetched in the browser after the page, so the server-rendered page and the layout stay the same for everyone (NFR-02).
import { useEffect, useMemo, useState } from "react";
import { SkyHost, type SkyHostProps } from "@/components/sky/SkyHost";
import { personalEdges, type PersonalLinkEnds } from "@/lib/personal-edges";
import { useAccount } from "@/lib/use-account";
import { PERSONAL_LINKS_CHANGED } from "@/components/marks/PersonalLinks";

type Listed = { id: string; other: { mbid: string }; label: string };

export function PersonalSky(props: Omit<SkyHostProps, "overlayEdges">) {
  const account = useAccount();
  const centre = props.graph.centre;
  const [links, setLinks] = useState<PersonalLinkEnds[]>([]);

  const signedIn = account?.signedIn === true;
  useEffect(() => {
    if (!signedIn) return;
    let live = true;
    const load = () =>
      fetch(`/api/me/links?artist=${centre}`, { cache: "no-store" })
        .then((r) => (r.ok ? (r.json() as Promise<Listed[]>) : []))
        .then((list) => {
          if (live) setLinks(list.map((l) => ({ id: l.id, from: centre, to: l.other.mbid, label: l.label })));
        })
        .catch(() => undefined);
    void load();
    window.addEventListener(PERSONAL_LINKS_CHANGED, load);
    return () => {
      live = false;
      window.removeEventListener(PERSONAL_LINKS_CHANGED, load);
    };
  }, [signedIn, centre]);

  const nodeIds = useMemo(() => new Set(props.graph.nodes.map((n) => n.id)), [props.graph]);
  // Signed out (or the session ended without a reload): nothing personal stays in the sky (security review of slice 3.4).
  const overlay = useMemo(() => (signedIn ? personalEdges(links, nodeIds) : []), [signedIn, links, nodeIds]);
  return <SkyHost {...props} overlayEdges={overlay} />;
}
