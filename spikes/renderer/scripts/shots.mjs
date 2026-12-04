import { chromium } from "playwright";
import { spawn } from "node:child_process";
const server = spawn("npx", ["vite", "preview", "--port", "4173", "--strictPort"], { shell: true, stdio: "ignore" });
await new Promise((r) => setTimeout(r, 2500));
const b = await chromium.launch({ channel: "msedge", args: ["--enable-gpu", "--ignore-gpu-blocklist", "--use-angle=d3d11"] });
for (const [id, url] of [["A", "a-sigma.html?mode=gpu"], ["B", "b-three.html"]]) {
  const p = await b.newPage({ viewport: { width: 1440, height: 900 } });
  await p.goto(`http://localhost:4173/${url}`); await p.waitForFunction(() => window.spike?.ready);
  await p.mouse.move(1000, 260); await p.waitForTimeout(3000);
  await p.screenshot({ path: `${process.argv[2]}/${id}.png` });
}
await b.close(); server.kill(); spawn("taskkill", ["/pid", String(server.pid), "/t", "/f"], { shell: true });
