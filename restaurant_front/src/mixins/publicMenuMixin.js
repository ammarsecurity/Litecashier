/**
 * Shared behaviour of the public menu and public order pages: loading the menu,
 * search, the sticky category bar with scroll-spy, and a quiet periodic refresh.
 *
 * The page must render `ref="sticky"` (search/category bar), `ref="cats"` (chip
 * row), chips with `:ref="'chip-' + i"` and sections with `:ref="'sec-' + i"`.
 *
 * Optional hooks on the page: onMenuLoaded(), onMenuRefreshed(), onNavLayout(offset).
 */
import { HTTP } from '../http/api.js';
import { buildMenuSections, filterMenuItems, prefersReducedMotion } from '@/utils/publicMenu.js';

const PAGE_CLASS = 'public-shop-page';
const REFRESH_MS = 60000;
const MIN_REFRESH_GAP_MS = 15000;

export default {
  data() {
    return {
      loading: true,
      error: null,
      items: [],
      categories: [],
      restaurantName: '',
      restaurantLogo: null,
      logoError: false,
      commercialUserId: null,
      search: '',
      activeIndex: 0,
      acceptingOrders: true,
      orderingUnavailableMessage: '',
    };
  },
  computed: {
    visibleItems() {
      return filterMenuItems(this.items, this.search);
    },
    menuSections() {
      return buildMenuSections(this.visibleItems, this.categories);
    },
  },
  watch: {
    menuSections() {
      this.$nextTick(this.updateActiveSection);
    },
    activeIndex(index) {
      const chip = this.$refs['chip-' + index];
      const el = Array.isArray(chip) ? chip[0] : chip;
      const nav = this.$refs.cats;
      if (!el || !nav) return;
      // Keep the active chip visible without moving the page vertically.
      const navRect = nav.getBoundingClientRect();
      const chipRect = el.getBoundingClientRect();
      const delta = chipRect.left + chipRect.width / 2 - (navRect.left + navRect.width / 2);
      nav.scrollBy({ left: delta, behavior: prefersReducedMotion() ? 'auto' : 'smooth' });
    },
  },
  mounted() {
    this.commercialUserId =
      this.$route.params.commercialUserId || this.$route.query.commercialUserId;
    document.documentElement.classList.add(PAGE_CLASS);

    if (!this.commercialUserId) {
      this.error = this.$t('restaurantNotFound') || 'المطعم غير موجود';
      this.loading = false;
      return;
    }

    this.onMenuScroll = () => {
      if (this.menuScrollRaf) return;
      this.menuScrollRaf = requestAnimationFrame(() => {
        this.menuScrollRaf = null;
        this.updateActiveSection();
      });
    };
    window.addEventListener('scroll', this.onMenuScroll, { passive: true });
    window.addEventListener('resize', this.onMenuScroll, { passive: true });

    // Keep prices, photos, categories and the online/offline state fresh.
    this.menuRefreshTimer = setInterval(this.refreshMenu, REFRESH_MS);
    this.onMenuVisibility = () => {
      if (document.visibilityState === 'visible') this.refreshMenu();
    };
    document.addEventListener('visibilitychange', this.onMenuVisibility);

    this.loadCategories();
    this.loadMenu();
  },
  beforeDestroy() {
    document.documentElement.classList.remove(PAGE_CLASS);
    if (this.onMenuScroll) {
      window.removeEventListener('scroll', this.onMenuScroll);
      window.removeEventListener('resize', this.onMenuScroll);
    }
    if (this.menuScrollRaf) cancelAnimationFrame(this.menuScrollRaf);
    if (this.menuRefreshTimer) clearInterval(this.menuRefreshTimer);
    if (this.onMenuVisibility) {
      document.removeEventListener('visibilitychange', this.onMenuVisibility);
    }
  },
  methods: {
    applyMenuData(menuData) {
      this.restaurantName = menuData.restaurantName || '';
      if ((menuData.logo || null) !== this.restaurantLogo) {
        this.restaurantLogo = menuData.logo || null;
        this.logoError = false;
      }
      this.acceptingOrders = menuData.acceptingOrders !== false;
      this.orderingUnavailableMessage = this.acceptingOrders
        ? ''
        : menuData.orderingUnavailableMessage || '';
      this.items = (menuData.items || []).map((item) => ({ ...item, imageError: false }));
      if (this.restaurantName) document.title = this.restaurantName;
    },
    async loadMenu() {
      try {
        this.loading = true;
        this.error = null;
        const response = await HTTP.get(`PublicMenu/${this.commercialUserId}`);
        const menuData = response?.data?.data;
        if (!menuData) {
          this.error = this.$t('errorFetchingMenuItems') || 'فشل تحميل القائمة';
          return;
        }
        this.applyMenuData(menuData);
        if (this.onMenuLoaded) this.onMenuLoaded();
      } catch (err) {
        console.error('Error loading menu:', err);
        this.error =
          err.response?.data?.message ||
          this.$t('errorFetchingMenuItems') ||
          'حدث خطأ أثناء تحميل القائمة';
      } finally {
        this.loading = false;
        this.$nextTick(this.updateActiveSection);
      }
    },
    async loadCategories() {
      try {
        const response = await HTTP.get(`PublicMenu/${this.commercialUserId}/categories`);
        const list = response?.data?.data;
        if (Array.isArray(list)) this.categories = list.filter(Boolean);
      } catch (err) {
        console.warn('Error loading categories:', err);
      }
    },
    /** Quiet background refresh: never shows a spinner or an error. */
    async refreshMenu() {
      if (this.loading || this.error || this.submitting || !this.commercialUserId) return;
      const now = Date.now();
      if (this.lastMenuRefreshAt && now - this.lastMenuRefreshAt < MIN_REFRESH_GAP_MS) return;
      this.lastMenuRefreshAt = now;
      try {
        const response = await HTTP.get(`PublicMenu/${this.commercialUserId}`);
        const menuData = response?.data?.data;
        if (!menuData) return;
        this.applyMenuData(menuData);
        if (this.onMenuRefreshed) this.onMenuRefreshed();
        this.loadCategories();
      } catch (err) {
        console.warn('refreshMenu', err);
      }
    },
    stickyOffset() {
      const sticky = this.$refs.sticky;
      return (sticky ? sticky.offsetHeight : 0) + 12;
    },
    sectionEl(index) {
      const ref = this.$refs['sec-' + index];
      return Array.isArray(ref) ? ref[0] : ref;
    },
    scrollToSection(index) {
      const el = this.sectionEl(index);
      if (!el) return;
      const top = el.getBoundingClientRect().top + window.pageYOffset - this.stickyOffset();
      this.activeIndex = index;
      window.scrollTo({ top, behavior: prefersReducedMotion() ? 'auto' : 'smooth' });
    },
    updateActiveSection() {
      const offset = this.stickyOffset();
      if (this.$el && this.$el.style) {
        this.$el.style.setProperty('--po-sticky-h', `${offset + 4}px`);
      }
      if (this.onNavLayout) this.onNavLayout(offset);
      const count = this.menuSections.length;
      if (!count) return;
      const line = offset + 4;
      let current = 0;
      for (let i = 0; i < count; i++) {
        const el = this.sectionEl(i);
        if (el && el.getBoundingClientRect().top <= line) current = i;
      }
      // At the very bottom, the last section wins even if it is short.
      if (window.innerHeight + window.pageYOffset >= document.documentElement.scrollHeight - 2) {
        current = count - 1;
      }
      if (current !== this.activeIndex) this.activeIndex = current;
    },
  },
};
