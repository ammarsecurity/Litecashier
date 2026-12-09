<template>
  <div class="po po--menu">
    <!-- Header -->
    <header class="po-top">
      <div class="po-wrap po-top-inner">
        <div class="po-logo">
          <img
            v-if="restaurantLogo && !logoError"
            :src="restaurantLogo"
            alt=""
            @error="logoError = true"
          />
          <span v-else aria-hidden="true">{{ initialOf(restaurantName) || '🍽' }}</span>
        </div>
        <div class="po-top-text">
          <h1 class="po-title">{{ restaurantName || ($t('publicMenu') || 'قائمة الطعام') }}</h1>
          <p
            v-if="showPublicOrdering && !loading && !error"
            class="po-status"
            :class="acceptingOrders ? 'po-status--open' : 'po-status--closed'"
          >
            <span class="po-status-dot" aria-hidden="true"></span>
            {{ acceptingOrders
              ? ($t('acceptingOrdersNow') || 'يستقبل الطلبات الآن')
              : ($t('notAcceptingOrdersNow') || 'الطلبات متوقفة مؤقتاً') }}
          </p>
          <p v-else-if="!loading && !error && items.length" class="po-subtitle">
            {{ $t('publicMenu') || 'قائمة الطعام' }} · {{ items.length }} {{ $t('menuDishes') || 'صنف' }}
          </p>
        </div>
      </div>
    </header>

    <!-- Loading skeleton -->
    <div v-if="loading" class="po-wrap po-skeleton" aria-busy="true">
      <div class="po-sk-bar"></div>
      <div class="po-sk-chips">
        <span v-for="n in 4" :key="'c' + n" class="po-sk-chip"></span>
      </div>
      <div class="po-list">
        <div v-for="n in 6" :key="'i' + n" class="po-sk-item">
          <div class="po-sk-lines">
            <span></span><span></span><span></span>
          </div>
          <div class="po-sk-img"></div>
        </div>
      </div>
    </div>

    <!-- Error -->
    <div v-else-if="error" class="po-wrap po-state">
      <div class="po-state-icon"><b-icon icon="wifi-off"></b-icon></div>
      <p class="po-state-text">{{ error }}</p>
      <button type="button" class="po-btn po-btn--ghost" @click="loadMenu">
        <b-icon icon="arrow-clockwise"></b-icon>
        {{ $t('retry') || 'إعادة المحاولة' }}
      </button>
    </div>

    <template v-else>
      <!-- Sticky search + categories -->
      <div ref="sticky" class="po-sticky">
        <div class="po-wrap">
          <div v-if="showPublicOrdering && !acceptingOrders" class="po-closed" role="status">
            <b-icon icon="clock-history" aria-hidden="true"></b-icon>
            <span>{{ orderingUnavailableMessage || $t('restaurantOfflineForOrders') }}</span>
          </div>

          <label class="po-search">
            <b-icon icon="search" class="po-search-icon" aria-hidden="true"></b-icon>
            <input
              v-model="search"
              type="search"
              inputmode="search"
              enterkeyhint="search"
              :placeholder="$t('searchItems') || 'ابحث عن صنف...'"
              :aria-label="$t('searchItems') || 'ابحث عن صنف...'"
            />
            <button
              v-if="search"
              type="button"
              class="po-search-clear"
              :aria-label="$t('clearSearch') || 'مسح البحث'"
              @click="search = ''"
            >
              <b-icon icon="x-circle-fill"></b-icon>
            </button>
          </label>

          <nav
            v-if="menuSections.length > 1"
            ref="cats"
            class="po-cats"
            :aria-label="$t('menuCategories') || 'أقسام القائمة'"
          >
            <button
              v-for="(section, i) in menuSections"
              :key="section.key"
              :ref="'chip-' + i"
              type="button"
              class="po-chip"
              :class="{ 'po-chip--active': activeIndex === i }"
              :aria-current="activeIndex === i ? 'true' : null"
              @click="scrollToSection(i)"
            >
              {{ section.title }}
              <span class="po-chip-count">{{ section.items.length }}</span>
            </button>
          </nav>
        </div>
      </div>

      <main class="po-wrap po-layout po-layout--menu">
        <section
          v-for="(section, i) in menuSections"
          :key="section.key"
          :ref="'sec-' + i"
          class="po-section"
        >
          <header class="po-section-head">
            <p v-if="section.parent" class="po-section-parent">{{ section.parent }}</p>
            <h2 class="po-section-title">{{ section.title }}</h2>
          </header>

          <div class="po-list">
            <button
              v-for="item in section.items"
              :key="item.id"
              type="button"
              class="po-item po-item--link"
              @click="openItem(item)"
            >
              <div class="po-item-text">
                <h3 class="po-item-name">{{ item.name }}</h3>
                <p v-if="item.description" class="po-item-desc">{{ item.description }}</p>
                <div class="po-item-price">
                  <span class="po-price">
                    {{ formatPrice(unitPrice(item)) }} <small>{{ currency }}</small>
                  </span>
                  <span v-if="discountPercent(item)" class="po-price-old">
                    {{ formatPrice(item.sellingPrice) }}
                  </span>
                </div>
              </div>

              <div class="po-item-media">
                <img
                  v-if="hasImage(item)"
                  :src="item.image"
                  :alt="item.name"
                  loading="lazy"
                  decoding="async"
                  @error="onImageError(item)"
                />
                <div v-else class="po-item-ph" :style="placeholderStyle(item)" aria-hidden="true">
                  {{ initialOf(item.name) }}
                </div>
                <span v-if="discountPercent(item)" class="po-badge">-{{ discountPercent(item) }}%</span>
              </div>
            </button>
          </div>
        </section>

        <div v-if="menuSections.length === 0" class="po-state po-state--inline">
          <div class="po-state-icon"><b-icon :icon="search ? 'search' : 'inbox'"></b-icon></div>
          <p class="po-state-text">
            {{ search
              ? ($t('noSearchResults') || 'لا توجد نتائج للبحث')
              : ($t('noItemsInCategory') || 'لا توجد عناصر') }}
          </p>
          <button v-if="search" type="button" class="po-btn po-btn--ghost" @click="search = ''">
            {{ $t('clearSearch') || 'مسح البحث' }}
          </button>
        </div>
      </main>

      <!-- Order / track actions (only when public ordering is enabled for the menu) -->
      <div v-if="showPublicOrdering" class="pm-actions">
        <router-link :to="orderLink" class="po-btn po-btn--primary pm-actions-main">
          <b-icon icon="bag-check-fill"></b-icon>
          {{ $t('orderNow') || 'اطلب الآن' }}
        </router-link>
        <router-link
          :to="trackLink"
          class="po-btn po-btn--ghost pm-actions-track"
          :aria-label="$t('trackOrder') || 'تتبع الطلب'"
        >
          <b-icon icon="geo-alt"></b-icon>
          <span class="pm-actions-track-label">{{ $t('trackOrder') || 'تتبع الطلب' }}</span>
        </router-link>
      </div>
    </template>

    <!-- Item details: bottom sheet on phones, centred dialog on larger screens -->
    <transition name="po-fade">
      <div v-if="selectedItem" class="pm-detail-backdrop" @click.self="selectedItem = null">
        <div
          class="pm-detail"
          role="dialog"
          aria-modal="true"
          :aria-label="selectedItem.name"
        >
          <button
            ref="detailClose"
            type="button"
            class="po-icon-btn pm-detail-close"
            :aria-label="$t('close') || 'إغلاق'"
            @click="selectedItem = null"
          >
            <b-icon icon="x-lg"></b-icon>
          </button>

          <div class="pm-detail-media">
            <img
              v-if="hasImage(selectedItem)"
              :src="selectedItem.image"
              :alt="selectedItem.name"
              @error="onImageError(selectedItem)"
            />
            <div v-else class="po-item-ph pm-detail-ph" :style="placeholderStyle(selectedItem)" aria-hidden="true">
              {{ initialOf(selectedItem.name) }}
            </div>
            <span v-if="discountPercent(selectedItem)" class="po-badge pm-detail-badge">
              -{{ discountPercent(selectedItem) }}%
            </span>
          </div>

          <div class="pm-detail-body">
            <p v-if="selectedItem.tags" class="po-section-parent">{{ categoryLabel(selectedItem.tags) }}</p>
            <h2 class="pm-detail-title">{{ selectedItem.name }}</h2>
            <p v-if="selectedItem.description" class="pm-detail-desc">{{ selectedItem.description }}</p>
            <div class="pm-detail-price">
              <span class="po-price">
                {{ formatPrice(unitPrice(selectedItem)) }} <small>{{ currency }}</small>
              </span>
              <span v-if="discountPercent(selectedItem)" class="po-price-old">
                {{ formatPrice(selectedItem.sellingPrice) }} {{ currency }}
              </span>
            </div>
            <router-link
              v-if="showPublicOrdering && acceptingOrders"
              :to="orderLink"
              class="po-btn po-btn--primary po-btn--block"
            >
              <b-icon icon="bag-plus"></b-icon>
              {{ $t('orderNow') || 'اطلب الآن' }}
            </router-link>
          </div>
        </div>
      </div>
    </transition>

    <footer class="po-footer" :class="{ 'po-footer--fab': showPublicOrdering }">
      <span>{{ restaurantName }}</span>
      <span class="po-footer-brand">Lite Casher</span>
    </footer>
  </div>
</template>

<script>
import publicMenuMixin from '@/mixins/publicMenuMixin.js';
import {
  hasItemImage,
  initialOf,
  placeholderStyle,
  unitPrice,
  discountPercent,
  formatPrice,
} from '@/utils/publicMenu.js';

export default {
  name: 'PublicMenuView',
  mixins: [publicMenuMixin],
  data() {
    return {
      selectedItem: null,
      currency: 'د.ع',
    };
  },
  computed: {
    orderLink() {
      return `/order/${this.commercialUserId}`;
    },
    trackLink() {
      return `/order-status/${this.commercialUserId}`;
    },
    /** Set VUE_APP_PUBLIC_MENU_ORDER_ENABLED=true to show the order buttons on the menu. */
    showPublicOrdering() {
      const flag = process.env.VUE_APP_PUBLIC_MENU_ORDER_ENABLED;
      return flag === 'true' || flag === '1';
    },
  },
  watch: {
    selectedItem(item) {
      document.documentElement.classList.toggle('po-scroll-lock', !!item);
      if (item) this.$nextTick(() => this.$refs.detailClose && this.$refs.detailClose.focus());
    },
  },
  mounted() {
    this.onKeydown = (e) => {
      if (e.key === 'Escape' && this.selectedItem) this.selectedItem = null;
    };
    window.addEventListener('keydown', this.onKeydown);
  },
  beforeDestroy() {
    document.documentElement.classList.remove('po-scroll-lock');
    if (this.onKeydown) window.removeEventListener('keydown', this.onKeydown);
  },
  methods: {
    hasImage: hasItemImage,
    initialOf,
    placeholderStyle(item) {
      return placeholderStyle(item.name);
    },
    unitPrice,
    discountPercent,
    formatPrice,
    onImageError(item) {
      this.$set(item, 'imageError', true);
    },
    openItem(item) {
      this.selectedItem = item;
    },
    categoryLabel(tags) {
      return String(tags || '').split('›').map((p) => p.trim()).filter(Boolean).join(' · ');
    },
    /** publicMenuMixin hook: keep an open item in step with a background refresh. */
    onMenuRefreshed() {
      if (!this.selectedItem) return;
      this.selectedItem = this.items.find((i) => i.id === this.selectedItem.id) || null;
    },
  },
};
</script>

<style scoped src="../assets/css/public-shop.css"></style>
<style src="../assets/css/public-shop-global.css"></style>

<style scoped>
.po-subtitle {
  margin: 0.25rem 0 0;
  font-size: 0.8125rem;
  font-weight: 700;
  color: var(--po-muted);
}

/* Whole card is the tap target. */
.po-item--link {
  width: 100%;
  text-align: start;
  font: inherit;
  color: inherit;
  cursor: pointer;
}

.po-item--link:active {
  transform: scale(0.99);
}

/* ---------- Order / track actions ---------- */
.pm-actions {
  position: fixed;
  z-index: 80;
  inset-inline: 1rem;
  bottom: calc(1rem + env(safe-area-inset-bottom, 0px));
  display: flex;
  gap: 0.6rem;
  max-width: 560px;
  margin-inline: auto;
}

.pm-actions-main {
  flex: 1;
  min-height: 56px;
  border-radius: 18px;
  box-shadow: 0 12px 30px color-mix(in srgb, var(--po-accent) 40%, transparent);
}

.pm-actions-track {
  min-height: 56px;
  border-radius: 18px;
  box-shadow: 0 8px 24px rgba(17, 24, 39, 0.12);
}

@media (max-width: 380px) {
  .pm-actions-track-label {
    display: none;
  }
}

/* ---------- Item details ---------- */
.pm-detail-backdrop {
  position: fixed;
  inset: 0;
  z-index: 150;
  display: flex;
  align-items: flex-end;
  justify-content: center;
  background: rgba(17, 24, 39, 0.5);
}

.pm-detail {
  position: relative;
  width: 100%;
  max-height: 92vh;
  max-height: 92dvh;
  overflow-y: auto;
  overscroll-behavior: contain;
  background: var(--po-surface);
  border-radius: 24px 24px 0 0;
  box-shadow: 0 -10px 40px rgba(17, 24, 39, 0.2);
  animation: pm-sheet-in 0.32s var(--po-ease);
}

@keyframes pm-sheet-in {
  from { transform: translateY(40px); opacity: 0; }
}

@keyframes pm-pop-in {
  from { transform: scale(0.95); opacity: 0; }
}

.pm-detail-close {
  position: absolute;
  top: 0.75rem;
  inset-inline-end: 0.75rem;
  z-index: 2;
  background: rgba(255, 255, 255, 0.92);
  box-shadow: 0 2px 10px rgba(17, 24, 39, 0.15);
}

.pm-detail-media {
  position: relative;
  aspect-ratio: 4 / 3;
  max-height: 46vh;
  width: 100%;
  background: var(--po-bg);
}

.pm-detail-media img {
  width: 100%;
  height: 100%;
  object-fit: cover;
}

.pm-detail-ph {
  width: 100%;
  height: 100%;
  border-radius: 0;
  font-size: 5rem;
}

.pm-detail-badge {
  top: 0.85rem;
  inset-inline-start: 0.85rem;
  font-size: 0.85rem;
  padding: 0.2rem 0.6rem;
}

.pm-detail-body {
  padding: 1.25rem 1.25rem calc(1.25rem + env(safe-area-inset-bottom, 0px));
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
}

.pm-detail-title {
  margin: 0;
  font-size: 1.4rem;
  font-weight: 800;
  line-height: 1.35;
  overflow-wrap: anywhere;
}

.pm-detail-desc {
  margin: 0;
  color: var(--po-muted);
  font-size: 0.95rem;
  line-height: 1.7;
  white-space: pre-line;
}

.pm-detail-price {
  display: flex;
  align-items: baseline;
  gap: 0.6rem;
  margin: 0.25rem 0 0.5rem;
}

.pm-detail-price .po-price {
  font-size: 1.4rem;
}

@media (min-width: 640px) {
  .pm-detail-backdrop {
    align-items: center;
    padding: 1.5rem;
  }

  .pm-detail {
    max-width: 480px;
    border-radius: 24px;
    animation-name: pm-pop-in;
  }

  .pm-detail-media {
    border-radius: 24px 24px 0 0;
    overflow: hidden;
  }
}

/* No cart column on the menu: use the full width on large screens. */
@media (min-width: 1024px) {
  .po-layout--menu {
    display: block;
  }

  .po-layout--menu .po-list {
    grid-template-columns: repeat(3, minmax(0, 1fr));
  }
}
</style>
