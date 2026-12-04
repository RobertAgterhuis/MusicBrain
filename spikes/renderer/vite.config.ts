import { resolve } from "node:path";
import { defineConfig } from "vite";

export default defineConfig({
  build: {
    rollupOptions: {
      input: {
        index: resolve(__dirname, "index.html"),
        sigma: resolve(__dirname, "a-sigma.html"),
        three: resolve(__dirname, "b-three.html"),
      },
    },
  },
  worker: { format: "es" },
});
