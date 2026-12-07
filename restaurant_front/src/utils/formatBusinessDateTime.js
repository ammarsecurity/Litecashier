/**
 * Display helpers for restaurant timestamps.
 * Backend stores DateTime.Now (Windows server local clock).
 * Values without Z/offset are shown as wall-clock as stored (no extra TZ shift).
 */

/** Prefer explicit env; otherwise browser/local calendar day for date inputs. */
export const BUSINESS_TIME_ZONE =
  process.env.VUE_APP_TIME_ZONE || "Asia/Baghdad";

function hasExplicitOffset(raw) {
  const s = String(raw).trim();
  if (/[zZ]\s*$/.test(s)) return true;
  // ...+03:00 or -0300 at end (after optional fractional seconds)
  return /[+-]\d{2}:?\d{2}\s*$/.test(s.replace(/\.\d+(?=[+-]|$)/, ""));
}

function pad2(n) {
  return String(n).padStart(2, "0");
}

/** Today's calendar date as YYYY-MM-DD (local machine — matches DateTime.Today on same PC). */
export function todayBusinessDateString() {
  const d = new Date();
  return `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())}`;
}

/** YYYY-MM-DD from a stored timestamp (wall clock if no offset). */
export function businessDateStringFrom(dateTime) {
  if (dateTime == null || dateTime === "") return "";

  const s = String(dateTime).trim();
  if (!hasExplicitOffset(s)) {
    if (s.includes("T")) return (s.split("T")[0] || "").trim();
    return (s.split(" ")[0] || s).trim();
  }

  const d = new Date(s);
  if (Number.isNaN(d.getTime())) {
    return (s.split("T")[0] || s.split(" ")[0] || s).trim();
  }

  const parts = new Intl.DateTimeFormat("en-CA", {
    timeZone: BUSINESS_TIME_ZONE,
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
  }).formatToParts(d);

  const get = (type) => parts.find((p) => p.type === type)?.value || "";
  return `${get("year")}-${get("month")}-${get("day")}`;
}

/** Display time only (12-hour). */
export function formatBusinessTime(dateTime) {
  if (dateTime == null || dateTime === "") return "";

  const s = String(dateTime).trim();
  if (!hasExplicitOffset(s)) {
    const timePart = s.includes("T") ? s.split("T")[1] : s.split(" ")[1];
    if (!timePart) return "";
    const [hh, mm] = timePart.split(":");
    const parsed = new Date();
    parsed.setHours(Number(hh) || 0, Number(mm) || 0, 0, 0);
    return new Intl.DateTimeFormat("ar-IQ", {
      hour: "2-digit",
      minute: "2-digit",
      hour12: true,
    }).format(parsed);
  }

  const d = new Date(s);
  if (Number.isNaN(d.getTime())) return "";
  return new Intl.DateTimeFormat("ar-IQ", {
    timeZone: BUSINESS_TIME_ZONE,
    hour: "2-digit",
    minute: "2-digit",
    hour12: true,
  }).format(d);
}

/** Display date only. */
export function formatBusinessDate(dateTime) {
  if (dateTime == null || dateTime === "") return "";

  const s = String(dateTime).trim();
  if (!hasExplicitOffset(s)) {
    const ymd = businessDateStringFrom(s);
    if (!ymd) return "";
    const [y, m, d] = ymd.split("-").map(Number);
    const local = new Date(y, (m || 1) - 1, d || 1);
    return new Intl.DateTimeFormat("ar-IQ", {
      year: "numeric",
      month: "long",
      day: "numeric",
    }).format(local);
  }

  const d = new Date(s);
  if (Number.isNaN(d.getTime())) return businessDateStringFrom(dateTime);

  return new Intl.DateTimeFormat("ar-IQ", {
    timeZone: BUSINESS_TIME_ZONE,
    year: "numeric",
    month: "long",
    day: "numeric",
  }).format(d);
}

/**
 * Format timestamp for reports/lists: "YYYY-MM-DD HH:mm:ss"
 * Server-local values (no Z) are shown as stored — no Baghdad re-conversion.
 */
export function formatBusinessDateTime(dateTime) {
  if (dateTime == null || dateTime === "") return "";

  const s = String(dateTime).trim();
  if (!hasExplicitOffset(s)) {
    if (s.includes("T")) {
      const [date, timePart] = s.split("T");
      const time = timePart ? timePart.split(".")[0].slice(0, 8) : "";
      return time ? `${date} ${time}` : date;
    }
    return (s.split(" ")[0] || s).trim();
  }

  const d = new Date(s);
  if (Number.isNaN(d.getTime())) {
    if (s.includes("T")) {
      const [date, timePart] = s.split("T");
      const time = timePart ? timePart.split(".")[0] : "";
      return time ? `${date} ${time}` : date;
    }
    return (s.split(" ")[0] || s).trim();
  }

  const parts = new Intl.DateTimeFormat("en-CA", {
    timeZone: BUSINESS_TIME_ZONE,
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
    hour12: false,
  }).formatToParts(d);

  const get = (type) => parts.find((p) => p.type === type)?.value || "";
  return `${get("year")}-${get("month")}-${get("day")} ${get("hour")}:${get("minute")}:${get("second")}`;
}
