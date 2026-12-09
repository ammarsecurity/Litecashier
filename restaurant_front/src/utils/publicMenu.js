/**
 * Helpers shared by the public menu (/menu/:id) and public order (/order/:id) pages.
 */
import { hasRealProductImage } from '@/utils/productImage.js';

export const UNCATEGORIZED = 'أخرى';
const CATEGORY_SEPARATOR = '›';

// Soft tints for items without a photo (picked by name, so stable per item).
const PLACEHOLDER_TINTS = [
  ['#fff1e6', '#c2410c'],
  ['#ecfdf5', '#047857'],
  ['#eff6ff', '#1d4ed8'],
  ['#fdf2f8', '#be185d'],
  ['#f5f3ff', '#6d28d9'],
  ['#fefce8', '#a16207'],
  ['#f0fdfa', '#0f766e'],
];

/** Arabic-aware normalisation so "احمد" matches "أحمد", "قهوه" matches "قهوة", etc. */
export function normalizeText(value) {
  return String(value || '')
    .toLowerCase()
    .replace(/[ً-ٰٟـ]/g, '')
    .replace(/[أإآٱ]/g, 'ا')
    .replace(/ة/g, 'ه')
    .replace(/ى/g, 'ي')
    .replace(/\s+/g, ' ')
    .trim();
}

export function filterMenuItems(items, query) {
  const q = normalizeText(query);
  if (!q) return items;
  return items.filter((item) =>
    normalizeText(
      `${item.name} ${item.description || ''} ${item.tags || ''} ${item.code || ''}`
    ).includes(q)
  );
}

/** Category order: as the restaurant returns them, then any others alphabetically. */
function orderedCategoryKeys(categories, items) {
  const seen = new Set();
  const ordered = [];
  const push = (name) => {
    const key = name || UNCATEGORIZED;
    if (!seen.has(key)) {
      seen.add(key);
      ordered.push(key);
    }
  };
  (categories || []).forEach(push);
  [...new Set(items.map((i) => i.tags || UNCATEGORIZED))]
    .sort((a, b) => a.localeCompare(b, 'ar'))
    .forEach(push);
  return ordered;
}

/**
 * Group items into sections. Empty categories are skipped; "Parent › Child"
 * names show the child as the title and the parent above it.
 */
export function buildMenuSections(items, categories) {
  const groups = {};
  items.forEach((item) => {
    const key = item.tags || UNCATEGORIZED;
    (groups[key] = groups[key] || []).push(item);
  });
  return orderedCategoryKeys(categories, items)
    .filter((key) => groups[key] && groups[key].length)
    .map((key) => {
      const parts = key
        .split(CATEGORY_SEPARATOR)
        .map((p) => p.trim())
        .filter(Boolean);
      return {
        key,
        title: parts.length ? parts[parts.length - 1] : key,
        parent: parts.length > 1 ? parts.slice(0, -1).join(' · ') : '',
        items: groups[key],
      };
    });
}

export function hasItemImage(item) {
  return !!item && !item.imageError && hasRealProductImage(item.image);
}

export function initialOf(name) {
  const text = String(name || '').trim();
  return text ? Array.from(text)[0] : '';
}

export function placeholderStyle(name) {
  const text = String(name || '');
  let hash = 0;
  for (let i = 0; i < text.length; i++) hash = (hash * 31 + text.charCodeAt(i)) >>> 0;
  const [bg, fg] = PLACEHOLDER_TINTS[hash % PLACEHOLDER_TINTS.length];
  return { background: bg, color: fg };
}

export function unitPrice(item) {
  return item.discountPrice || item.sellingPrice;
}

export function discountPercent(item) {
  if (!item?.discountPrice || !item.sellingPrice || item.discountPrice >= item.sellingPrice) {
    return 0;
  }
  return Math.round(((item.sellingPrice - item.discountPrice) / item.sellingPrice) * 100);
}

export function formatPrice(price) {
  return new Intl.NumberFormat('ar-IQ').format(price || 0);
}

export function prefersReducedMotion() {
  return !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
}
