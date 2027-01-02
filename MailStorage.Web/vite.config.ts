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
  test: {
    include: ["src/**/*.test.ts"],
    coverage: {
      provider: "v8",
      reporter: ["text", "html"],
      include: [
        "src/archive-state.ts",
        "src/compose-files.ts",
        "src/error-message.ts",
        "src/folder-order.ts",
        "src/folder-retention.ts",
        "src/mail-paging.ts",
        "src/mail-size.ts",
        "src/message-links.ts",
        "src/name-order.ts",
        "src/rule-form.ts"
      ],
      thresholds: {
        lines: 80,
        functions: 80,
        branches: 75,
        statements: 80
      }
    }
  }
});
