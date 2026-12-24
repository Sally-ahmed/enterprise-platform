import { HttpClient, HttpParams } from '@angular/common/http';

/** Router path for a link inside this portal, or null when it belongs to another site. */
export function localPath(link: string): string | null {
  const url = new URL(link, location.origin);
  return url.origin === location.origin ? url.pathname + url.search : null;
}

/** Downloads with the user's token, which a plain link cannot send. */
export function downloadFile(http: HttpClient, url: string, params?: HttpParams, fallbackName = 'download'): void {
  http.get(url, { params, responseType: 'blob', observe: 'response' }).subscribe((res) => {
    const href = URL.createObjectURL(res.body!);
    const link = document.createElement('a');
    link.href = href;
    link.download = nameFrom(res.headers.get('content-disposition')) ?? fallbackName;
    link.click();
    setTimeout(() => URL.revokeObjectURL(href), 10_000);
  });
}

export function nameFrom(disposition: string | null): string | null {
  const encoded = disposition?.split("filename*=UTF-8''")[1]?.split(';')[0];
  if (encoded) return decodeURIComponent(encoded);
  const plain = disposition?.split('filename=')[1]?.split(';')[0];
  return plain ? plain.replaceAll('"', '').trim() : null;
}
