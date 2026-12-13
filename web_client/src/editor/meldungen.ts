// Status- und Fehlermeldungen des Editors (nur DOM).


export function setStatus(message: string): void {
  document.getElementById("editor-status")!.textContent = message;
}

export function setLoginStatus(message: string, isError: boolean): void {
  const el = document.getElementById("login-status")!;
  el.textContent = message;
  el.style.color = isError ? "#e67878" : "#96e696";
}

export function showError(message: string): void {
  const banner = document.getElementById("error-banner")!;
  banner.textContent = message;
  banner.classList.remove("hidden");
}

export function clearError(): void {
  document.getElementById("error-banner")!.classList.add("hidden");
}

export function reportError(exc: unknown): void {
  showError(exc instanceof Error ? exc.message : String(exc));
}
