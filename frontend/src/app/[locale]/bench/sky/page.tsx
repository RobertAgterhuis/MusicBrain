// NFR-01 render benchmark (≥ 50 fps with 2,000 nodes): only served when SONSTELLATION_BENCH=1, otherwise 404. Not linked anywhere.
import { notFound } from "next/navigation";
import { SkyBench } from "./SkyBench";

export const dynamic = "force-dynamic";

export default async function SkyBenchPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  if (process.env.SONSTELLATION_BENCH !== "1") notFound();
  const sp = await searchParams;
  const nodes = Math.min(5000, Math.max(10, Number(sp.nodes ?? 2000) || 2000));
  const tier = sp.tier === "reduced" || sp.tier === "flat" || sp.tier === "static" ? sp.tier : "full";
  return (
    <main className="fixed inset-0 bg-sky-950">
      <SkyBench nodes={nodes} tier={tier} />
    </main>
  );
}
