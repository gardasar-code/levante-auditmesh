const entities: Record<string, string> = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' };

function escapeHtml(text: string): string {
  return text.replace(/[&<>"']/g, (character) => entities[character] ?? character);
}

export function showNote(element: { innerHTML: string }, note: string): void {
  element.innerHTML = `<p>${note}</p>`;
}

export function showCustomer(element: { innerHTML: string }, customer: string): void {
  element.innerHTML = `<strong>${escapeHtml(customer)}</strong>`;
}
