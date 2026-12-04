// Runs the seeded layout in a Web Worker; falls back to the main thread when workers are unavailable (same function, same result).
import type { SkyGraph, SkyLayout } from "./port";

export function runLayout(graph: SkyGraph, seed: number): Promise<SkyLayout> {
  return new Promise((resolve, reject) => {
    let worker: Worker;
    try {
      worker = new Worker(new URL("./layout.worker.ts", import.meta.url), { type: "module" });
    } catch {
      import("./layout").then((m) => resolve(m.computeSkyLayout(graph, seed)), reject);
      return;
    }
    worker.onmessage = (e: MessageEvent<SkyLayout>) => {
      resolve(e.data);
      worker.terminate();
    };
    worker.onerror = () => {
      worker.terminate();
      import("./layout").then((m) => resolve(m.computeSkyLayout(graph, seed)), reject);
    };
    worker.postMessage({ graph, seed });
  });
}
