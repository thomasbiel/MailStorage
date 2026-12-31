import { defineConfig } from "vitest/config";

export default defineConfig({
  server: {
    host: "127.0.0.1",
    proxy: { "/api": { target: "http://127.0.0.1:11411", changeOrigin: true } }
  },
  build: {
    outDir: "../MailStorage/wwwroot",
    emptyOutDir: true,
    license: { fileName: "frontend-licenses.md" }
  },
  test: { include: ["src/**/*.test.ts"] }
});
