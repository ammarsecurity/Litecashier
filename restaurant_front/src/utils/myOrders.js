/**
 * Orders a customer placed from this device, remembered per restaurant in
 * localStorage so they can get back to tracking without typing the order code.
 */
import { HTTP } from '../http/api.js';

const MAX_ORDERS = 10;
const MAX_AGE_MS = 7 * 24 * 60 * 60 * 1000;
/** Orders older than this are no longer offered as "your current order". */
const ACTIVE_WINDOW_MS = 24 * 60 * 60 * 1000;

export const ACTIVE_STATUSES = ['Pending', 'Processing', 'Ready'];

function storageKey(commercialUserId) {
  return `po-my-orders-${commercialUserId}`;
}

function read(commercialUserId) {
  try {
    const list = JSON.parse(localStorage.getItem(storageKey(commercialUserId)) || '[]');
    return Array.isArray(list) ? list : [];
  } catch (e) {
    return [];
  }
}

function write(commercialUserId, list) {
  try {
    localStorage.setItem(storageKey(commercialUserId), JSON.stringify(list));
  } catch (e) {
    /* storage unavailable (private mode) — not critical */
  }
}

/** Newest first, without entries older than a week. */
export function getMyOrders(commercialUserId) {
  const now = Date.now();
  return read(commercialUserId)
    .filter((o) => o && o.code && now - (o.at || 0) < MAX_AGE_MS)
    .sort((a, b) => (b.at || 0) - (a.at || 0));
}

export function getActiveOrders(commercialUserId) {
  const now = Date.now();
  return getMyOrders(commercialUserId).filter(
    (o) => now - (o.at || 0) < ACTIVE_WINDOW_MS && ACTIVE_STATUSES.includes(o.status || 'Pending')
  );
}

/** Add or update an order; keeps the original time it was placed. */
export function rememberOrder(commercialUserId, order) {
  const code = String(order.code || '').trim();
  if (!commercialUserId || !code) return;
  const list = getMyOrders(commercialUserId);
  const existing = list.find((o) => o.code === code);
  const entry = {
    code,
    at: existing?.at || order.at || Date.now(),
    status: order.status || existing?.status || 'Pending',
    total: order.total != null ? order.total : existing?.total ?? null,
  };
  write(
    commercialUserId,
    [entry, ...list.filter((o) => o.code !== code)].slice(0, MAX_ORDERS)
  );
}

export function forgetOrder(commercialUserId, code) {
  write(
    commercialUserId,
    getMyOrders(commercialUserId).filter((o) => o.code !== code)
  );
}

/**
 * Refresh the stored status of the given orders from the server.
 * Orders the server no longer knows are forgotten. Returns the updated list.
 */
export async function refreshOrderStatuses(commercialUserId, orders) {
  await Promise.all(
    orders.map(async (o) => {
      try {
        const res = await HTTP.get(
          `PublicMenu/${commercialUserId}/order-status/${encodeURIComponent(o.code)}`
        );
        const data = res?.data?.data;
        if (data && !res.data.errorStatus) {
          rememberOrder(commercialUserId, { code: o.code, status: data.orderStatus, total: data.total });
        }
      } catch (err) {
        if (err?.response?.status === 404) forgetOrder(commercialUserId, o.code);
        // other errors (offline, 5xx): keep the last known status
      }
    })
  );
  return getMyOrders(commercialUserId);
}

export function trackingUrl(commercialUserId, code) {
  return `${window.location.origin}/order-status/${commercialUserId}/${encodeURIComponent(code)}`;
}

/**
 * Share a link with the system share sheet when available (phones),
 * otherwise copy it. Resolves to 'shared', 'copied', 'cancelled' or 'failed'.
 */
export async function shareOrCopy(url, title) {
  if (navigator.share) {
    try {
      await navigator.share({ title, url });
      return 'shared';
    } catch (err) {
      if (err && err.name === 'AbortError') return 'cancelled';
      // fall through to copying
    }
  }
  try {
    if (navigator.clipboard && window.isSecureContext) {
      await navigator.clipboard.writeText(url);
      return 'copied';
    }
  } catch (e) {
    /* fall back below */
  }
  try {
    const area = document.createElement('textarea');
    area.value = url;
    area.setAttribute('readonly', '');
    area.style.position = 'fixed';
    area.style.opacity = '0';
    document.body.appendChild(area);
    area.select();
    const ok = document.execCommand('copy');
    document.body.removeChild(area);
    return ok ? 'copied' : 'failed';
  } catch (e) {
    return 'failed';
  }
}
