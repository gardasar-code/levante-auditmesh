/** Addresses come from other systems. Only a web page becomes a link. */
export const isPage = (url: string | null | undefined): url is string => typeof url === 'string' && /^https?:\/\//i.test(url);
