export function reportClientError(context: string, error: unknown): void {
  const detail = error instanceof Error ? { name: error.name, message: error.message, stack: error.stack } : error;
  console.error(`[MailStorage] ${context}`, detail);
}

export function installClientErrorHandlers(target: Window = window): void {
  target.addEventListener("error", (event) => {
    reportClientError("Unbehandelter Fehler", event.error ?? event.message);
  });
  target.addEventListener("unhandledrejection", (event) => {
    reportClientError("Unbehandelte Promise-Ablehnung", event.reason);
  });
}
