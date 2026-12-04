/** A full-page navigation to a server route (the second pass of `/oauth/authorize`, DD-MCP-19). A module of its own so tests can observe it. */
export function navigateTo(url: string): void {
  window.location.assign(url);
}
