/** A full load on purpose: the data of the earlier session must not stay in the memory of the page. */
export function leaveTo(path: string) {
  window.location.assign(path);
}
