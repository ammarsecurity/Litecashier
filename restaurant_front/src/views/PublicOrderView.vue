<template>
  <div class="po" :class="{ 'po--sheet-open': sheetOpen }">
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
          <h1 class="po-title">{{ restaurantName || ($t('publicOrder') || 'اطلب الآن') }}</h1>
          <p
            v-if="!loading && !error"
            class="po-status"
            :class="acceptingOrders ? 'po-status--open' : 'po-status--closed'"
          >
            <span class="po-status-dot" aria-hidden="true"></span>
            {{ acceptingOrders
              ? ($t('acceptingOrdersNow') || 'يستقبل الطلبات الآن')
              : ($t('notAcceptingOrdersNow') || 'الطلبات متوقفة مؤقتاً') }}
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
      <!-- Orders placed from this device that are still in progress -->
      <div v-if="activeOrders.length" class="po-wrap po-track-list">
        <router-link
          v-for="o in activeOrders"
          :key="o.code"
          class="po-track"
          :class="'po-track--' + String(o.status || 'Pending').toLowerCase()"
          :to="{ name: 'orderStatus', params: { commercialUserId: String(commercialUserId), orderCode: o.code } }"
        >
          <span class="po-track-icon" aria-hidden="true">
            <b-icon :icon="orderStatusIcon(o.status)"></b-icon>
          </span>
          <span class="po-track-text">
            <strong>{{ $t('yourOrder') || 'طلبك' }} <bdi dir="ltr">#{{ o.code }}</bdi></strong>
            <span>{{ orderStatusLabel(o.status) }}</span>
          </span>
          <span class="po-track-cta">
            {{ $t('trackOrder') || 'تتبع الطلب' }}
            <b-icon :icon="isLtr ? 'chevron-right' : 'chevron-left'" aria-hidden="true"></b-icon>
          </span>
        </router-link>
      </div>

      <!-- Sticky search + categories -->
      <div ref="sticky" class="po-sticky">
        <div class="po-wrap">
          <div v-if="!acceptingOrders" class="po-closed" role="status">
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

      <div class="po-wrap po-layout">
        <!-- Menu -->
        <main class="po-menu">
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
              <article
                v-for="item in section.items"
                :key="item.id"
                class="po-item"
                :class="{ 'po-item--in-cart': getCartQty(item.id) > 0 }"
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

                  <div class="po-item-action">
                    <div v-if="getCartQty(item.id) > 0" class="po-stepper">
                      <button
                        type="button"
                        :aria-label="$t('decreaseQuantity') || 'إنقاص الكمية'"
                        @click="decreaseItem(item)"
                      >
                        <b-icon :icon="getCartQty(item.id) === 1 ? 'trash' : 'dash'"></b-icon>
                      </button>
                      <span aria-live="polite">{{ getCartQty(item.id) }}</span>
                      <button
                        type="button"
                        :aria-label="$t('increaseQuantity') || 'زيادة الكمية'"
                        @click="addToCart(item)"
                      >
                        <b-icon icon="plus"></b-icon>
                      </button>
                    </div>
                    <button
                      v-else
                      type="button"
                      class="po-add"
                      :aria-label="($t('addToCart') || 'أضف للسلة') + ': ' + item.name"
                      @click="addToCart(item)"
                    >
                      <b-icon icon="plus-lg"></b-icon>
                    </button>
                  </div>
                </div>
              </article>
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

        <!-- Cart: side panel on desktop, bottom sheet on mobile -->
        <aside class="po-side">
          <transition name="po-fade">
            <div v-if="sheetOpen" class="po-backdrop" @click="sheetOpen = false"></div>
          </transition>

          <div
            class="po-cart"
            :class="{ 'po-cart--open': sheetOpen }"
            role="region"
            :aria-label="$t('yourCart') || 'سلتك'"
          >
            <div class="po-cart-head">
              <span class="po-cart-grip" aria-hidden="true"></span>
              <h2 class="po-cart-title">
                {{ $t('yourCart') || 'سلتك' }}
                <span v-if="cartCount" class="po-cart-count">{{ cartCount }}</span>
              </h2>
              <button
                type="button"
                class="po-icon-btn po-cart-close"
                :aria-label="$t('close') || 'إغلاق'"
                @click="sheetOpen = false"
              >
                <b-icon icon="x-lg"></b-icon>
              </button>
            </div>

            <div class="po-cart-body">
              <div v-if="cartItems.length === 0" class="po-cart-empty">
                <div class="po-state-icon"><b-icon icon="bag"></b-icon></div>
                <p class="po-cart-empty-title">{{ $t('emptyCart') || 'السلة فارغة' }}</p>
                <p class="po-muted">{{ $t('cartEmptyHint') || 'أضف أصنافاً من القائمة' }}</p>
              </div>

              <template v-else>
                <ul class="po-lines">
                  <li v-for="(line, index) in cartItems" :key="line.id" class="po-line">
                    <div class="po-line-info">
                      <span class="po-line-name">{{ line.name }}</span>
                      <span class="po-line-price">
                        {{ formatPrice(line.price * line.quantity) }} {{ currency }}
                      </span>
                    </div>
                    <div class="po-stepper po-stepper--sm">
                      <button
                        type="button"
                        :aria-label="$t('decreaseQuantity') || 'إنقاص الكمية'"
                        @click="decreaseQuantity(index)"
                      >
                        <b-icon :icon="line.quantity === 1 ? 'trash' : 'dash'"></b-icon>
                      </button>
                      <span>{{ line.quantity }}</span>
                      <button
                        type="button"
                        :aria-label="$t('increaseQuantity') || 'زيادة الكمية'"
                        @click="increaseQuantity(index)"
                      >
                        <b-icon icon="plus"></b-icon>
                      </button>
                    </div>
                  </li>
                </ul>

                <fieldset class="po-field">
                  <legend class="po-label">{{ $t('orderType') || 'نوع الطلب' }}</legend>
                  <div class="po-segment" role="radiogroup">
                    <button
                      type="button"
                      role="radio"
                      :aria-checked="orderType === 'Takeaway' ? 'true' : 'false'"
                      :class="{ 'is-active': orderType === 'Takeaway' }"
                      @click="orderType = 'Takeaway'"
                    >
                      <b-icon icon="bag"></b-icon>
                      {{ $t('pickupFromRestaurant') || 'استلام من المطعم' }}
                    </button>
                    <button
                      type="button"
                      role="radio"
                      :aria-checked="orderType === 'Delivery' ? 'true' : 'false'"
                      :class="{ 'is-active': orderType === 'Delivery' }"
                      @click="orderType = 'Delivery'"
                    >
                      <b-icon icon="truck"></b-icon>
                      {{ $t('delivery') || 'توصيل' }}
                    </button>
                  </div>
                </fieldset>

                <div class="po-field">
                  <label class="po-label" for="po-name">
                    {{ $t('customerName') || 'الاسم' }}
                    <span class="po-opt">{{ $t('optional') || 'اختياري' }}</span>
                  </label>
                  <input
                    id="po-name"
                    v-model.trim="customerName"
                    type="text"
                    class="po-input"
                    maxlength="100"
                    autocomplete="name"
                  />
                </div>

                <div class="po-field">
                  <label class="po-label" for="po-phone">
                    {{ $t('phoneNumber') || 'رقم الهاتف' }}
                    <span v-if="orderType !== 'Delivery'" class="po-opt">{{ $t('optional') || 'اختياري' }}</span>
                  </label>
                  <input
                    id="po-phone"
                    ref="phone"
                    v-model.trim="customerPhone"
                    type="tel"
                    inputmode="tel"
                    dir="ltr"
                    class="po-input"
                    :class="{ 'po-input--error': phoneError }"
                    maxlength="20"
                    autocomplete="tel"
                    placeholder="07xx xxx xxxx"
                    :aria-invalid="phoneError ? 'true' : 'false'"
                  />
                  <p v-if="phoneError" class="po-error">{{ phoneError }}</p>
                </div>

                <div v-if="orderType === 'Delivery'" class="po-field">
                  <label class="po-label" for="po-address">{{ $t('deliveryAddress') || 'عنوان التوصيل' }}</label>
                  <textarea
                    id="po-address"
                    ref="address"
                    v-model.trim="deliveryAddress"
                    class="po-input po-input--area"
                    :class="{ 'po-input--error': addressError }"
                    rows="2"
                    maxlength="500"
                    autocomplete="street-address"
                    :placeholder="$t('addressPlaceholder') || 'المنطقة، الشارع، أقرب نقطة دالة'"
                    :aria-invalid="addressError ? 'true' : 'false'"
                  ></textarea>
                  <p v-if="addressError" class="po-error">{{ addressError }}</p>
                </div>

                <div class="po-field">
                  <label class="po-label" for="po-notes">
                    {{ $t('notes') || 'ملاحظات' }}
                    <span class="po-opt">{{ $t('optional') || 'اختياري' }}</span>
                  </label>
                  <textarea
                    id="po-notes"
                    v-model.trim="orderNotes"
                    class="po-input po-input--area"
                    rows="2"
                    maxlength="500"
                    :placeholder="$t('orderNotesPlaceholder') || 'مثال: بدون بصل، صوص إضافي…'"
                  ></textarea>
                </div>

                <fieldset v-if="cardPaymentEnabled" class="po-field">
                  <legend class="po-label">{{ $t('paymentMethod') || 'طريقة الدفع' }}</legend>
                  <div class="po-segment" role="radiogroup">
                    <button
                      type="button"
                      role="radio"
                      :aria-checked="paymentMethod === 'Cash' ? 'true' : 'false'"
                      :class="{ 'is-active': paymentMethod === 'Cash' }"
                      @click="paymentMethod = 'Cash'"
                    >
                      <b-icon icon="cash-coin"></b-icon>
                      {{ $t('cash') || 'كاش' }}
                    </button>
                    <button
                      type="button"
                      role="radio"
                      :aria-checked="paymentMethod === 'Card' ? 'true' : 'false'"
                      :class="{ 'is-active': paymentMethod === 'Card' }"
                      @click="paymentMethod = 'Card'"
                    >
                      <b-icon icon="credit-card"></b-icon>
                      {{ $t('card') || 'بطاقة' }}
                    </button>
                  </div>
                </fieldset>
                <p v-else class="po-pay-note">
                  <b-icon icon="cash-coin" aria-hidden="true"></b-icon>
                  {{ $t('payOnReceipt') || 'الدفع نقداً عند الاستلام' }}
                </p>
              </template>
            </div>

            <div v-if="cartItems.length" class="po-cart-foot">
              <div class="po-total">
                <span>{{ $t('total') || 'المجموع' }}</span>
                <strong>{{ formatPrice(cartTotal) }} <small>{{ currency }}</small></strong>
              </div>
              <button
                type="button"
                class="po-btn po-btn--primary po-btn--block"
                :disabled="submitting || !acceptingOrders"
                @click="submitOrder"
              >
                <b-spinner v-if="submitting" small></b-spinner>
                <template v-else>
                  {{ acceptingOrders
                    ? ($t('confirmOrder') || 'تأكيد الطلب')
                    : ($t('notAcceptingOrdersNow') || 'الطلبات متوقفة مؤقتاً') }}
                </template>
              </button>
            </div>
          </div>
        </aside>
      </div>

      <!-- Mobile floating cart button -->
      <transition name="po-rise">
        <button
          v-if="cartCount > 0 && !sheetOpen"
          type="button"
          class="po-fab"
          :class="{ 'po-fab--bump': cartBump }"
          @click="sheetOpen = true"
        >
          <span class="po-fab-count">{{ cartCount }}</span>
          <span class="po-fab-label">{{ $t('viewCart') || 'عرض السلة' }}</span>
          <span class="po-fab-total">{{ formatPrice(cartTotal) }} <small>{{ currency }}</small></span>
        </button>
      </transition>
    </template>

    <CardPaymentWaitModal
      theme="light"
      :visible.sync="cardPaymentWait.show"
      :status="cardPaymentWait.status"
      :amount="cardPaymentWait.amount"
      :currency-code="cardPaymentWait.currencyCode"
      :device-name="cardPaymentWait.deviceName"
      :message="cardPaymentWait.message"
      :auth-code="cardPaymentWait.authCode"
      :ref-no="cardPaymentWait.refNo"
      :error-message="cardPaymentWait.errorMessage"
      :cancelling="cardPaymentWait.cancelling"
      @cancel="onPublicCardPaymentWaitCancel"
      @close="onPublicCardPaymentWaitClose"
    />

    <!-- Success -->
    <transition name="po-fade">
      <div v-if="showSuccessModal" class="po-modal-backdrop" role="dialog" aria-modal="true">
        <div class="po-modal">
          <div class="po-success-icon"><b-icon icon="check-lg"></b-icon></div>
          <h2 class="po-modal-title">{{ $t('orderSubmitted') || 'تم إرسال الطلب بنجاح!' }}</h2>
          <p class="po-muted">{{ $t('orderSuccessMessage') || 'شكراً لك، سيتم تحضير طلبك قريباً' }}</p>

          <div v-if="orderCode" class="po-code">
            <span class="po-code-label">{{ $t('orderNumber') || 'رقم الطلب' }}</span>
            <span class="po-code-value" dir="ltr">{{ orderCode }}</span>
            <span class="po-code-hint">{{ $t('orderTrackHint') || 'احتفظ برقم الطلب لمتابعة حالته' }}</span>
          </div>

          <div class="po-modal-actions">
            <button
              v-if="orderCode"
              type="button"
              class="po-btn po-btn--ghost po-btn--block"
              @click="shareTracking"
            >
              <b-icon :icon="shareState === 'copied' ? 'check2' : 'share'"></b-icon>
              {{ shareState === 'copied'
                ? ($t('linkCopied') || 'تم نسخ الرابط')
                : ($t('shareTrackingLink') || 'مشاركة رابط التتبع') }}
            </button>
            <router-link
              v-if="orderCode"
              class="po-btn po-btn--primary po-btn--block"
              :to="{ name: 'orderStatus', params: { commercialUserId: String(commercialUserId), orderCode } }"
            >
              <b-icon icon="geo-alt"></b-icon>
              {{ $t('trackOrder') || 'تتبع الطلب' }}
            </router-link>
            <button type="button" class="po-btn po-btn--ghost po-btn--block" @click="resetOrder">
              {{ $t('newOrder') || 'طلب جديد' }}
            </button>
          </div>
        </div>
      </div>
    </transition>

    <footer class="po-footer" :class="{ 'po-footer--fab': cartCount > 0 }">
      <span>{{ restaurantName }}</span>
      <span class="po-footer-brand">Lite Casher</span>
    </footer>
  </div>
</template>

<script>
import { HTTP } from '../http/api.js';
import CardPaymentWaitModal from '@/components/CardPaymentWaitModal.vue';
import publicCardPaymentMixin from '@/mixins/publicCardPaymentMixin.js';
import publicMenuMixin from '@/mixins/publicMenuMixin.js';
import {
  getActiveOrders,
  rememberOrder,
  refreshOrderStatuses,
  trackingUrl,
  shareOrCopy,
} from '@/utils/myOrders.js';
import {
  hasItemImage,
  initialOf,
  placeholderStyle,
  unitPrice,
  discountPercent,
  formatPrice,
} from '@/utils/publicMenu.js';

const CUSTOMER_STORAGE_KEY = 'po-customer';
const DESKTOP_QUERY = '(min-width: 1024px)';

function readJson(key) {
  try {
    const raw = localStorage.getItem(key);
    return raw ? JSON.parse(raw) : null;
  } catch (e) {
    return null;
  }
}

function writeJson(key, value) {
  try {
    if (value == null) localStorage.removeItem(key);
    else localStorage.setItem(key, JSON.stringify(value));
  } catch (e) {
    /* storage unavailable (private mode) — not critical */
  }
}

export default {
  name: 'PublicOrderView',
  components: {
    CardPaymentWaitModal,
  },
  mixins: [publicCardPaymentMixin, publicMenuMixin],
  data() {
    return {
      cartItems: [],
      sheetOpen: false,
      isDesktop: false,
      cartBump: false,
      attempted: false,
      paymentMethod: 'Cash',
      submitting: false,
      showSuccessModal: false,
      orderCode: '',
      orderType: 'Takeaway',
      customerName: '',
      customerPhone: '',
      deliveryAddress: '',
      orderNotes: '',
      currency: 'د.ع',
      activeOrders: [],
      shareState: '',
    };
  },
  computed: {
    isLtr() {
      return this.$i18n && this.$i18n.locale === 'en';
    },
    cartStorageKey() {
      return `po-cart-${this.commercialUserId}`;
    },
    cartCount() {
      return this.cartItems.reduce((sum, item) => sum + item.quantity, 0);
    },
    cartTotal() {
      return this.cartItems.reduce((sum, item) => sum + item.price * item.quantity, 0);
    },
    phoneError() {
      if (!this.attempted) return '';
      const digits = (this.customerPhone || '').replace(/\D/g, '');
      if (this.orderType === 'Delivery' && !digits) {
        return this.$t('fieldRequired') || 'هذا الحقل مطلوب';
      }
      if (digits && (digits.length < 7 || digits.length > 15)) {
        return this.$t('invalidPhone') || 'رقم الهاتف غير صحيح';
      }
      return '';
    },
    addressError() {
      if (!this.attempted || this.orderType !== 'Delivery') return '';
      return this.deliveryAddress ? '' : (this.$t('fieldRequired') || 'هذا الحقل مطلوب');
    },
  },
  watch: {
    cartItems: {
      deep: true,
      handler(lines) {
        if (!this.commercialUserId || this.loading) return;
        writeJson(
          this.cartStorageKey,
          lines.length ? lines.map((l) => ({ id: l.id, quantity: l.quantity })) : null
        );
      },
    },
    sheetOpen(open) {
      document.documentElement.classList.toggle('po-scroll-lock', open && !this.isDesktop);
    },
    orderType() {
      this.attempted = false;
    },
  },
  mounted() {
    document.documentElement.classList.add('public-order-page');
    if (!this.commercialUserId) return;

    const saved = readJson(CUSTOMER_STORAGE_KEY);
    if (saved) {
      this.customerName = saved.name || '';
      this.customerPhone = saved.phone || '';
      this.deliveryAddress = saved.address || '';
    }

    this.mq = window.matchMedia ? window.matchMedia(DESKTOP_QUERY) : null;
    this.onMediaChange = () => {
      this.isDesktop = !!(this.mq && this.mq.matches);
      if (this.isDesktop) this.sheetOpen = false;
      this.$nextTick(this.updateActiveSection);
    };
    this.onMediaChange();
    if (this.mq) {
      if (this.mq.addEventListener) this.mq.addEventListener('change', this.onMediaChange);
      else if (this.mq.addListener) this.mq.addListener(this.onMediaChange);
    }

    this.onKeydown = (e) => {
      if (e.key === 'Escape' && this.sheetOpen) this.sheetOpen = false;
    };
    window.addEventListener('keydown', this.onKeydown);

    this.loadPaymentCapabilities();

    // "Your order" bar: show what is stored right away, then confirm with the server.
    this.activeOrders = getActiveOrders(this.commercialUserId);
    this.refreshActiveOrders();
    this.activeOrdersTimer = setInterval(this.refreshActiveOrders, 30000);
  },
  beforeDestroy() {
    if (this.activeOrdersTimer) clearInterval(this.activeOrdersTimer);
    if (this.shareTimer) clearTimeout(this.shareTimer);
    document.documentElement.classList.remove('public-order-page', 'po-scroll-lock');
    if (this.onKeydown) window.removeEventListener('keydown', this.onKeydown);
    if (this.bumpTimer) clearTimeout(this.bumpTimer);
    if (this.mq) {
      if (this.mq.removeEventListener) this.mq.removeEventListener('change', this.onMediaChange);
      else if (this.mq.removeListener) this.mq.removeListener(this.onMediaChange);
    }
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
    async refreshActiveOrders() {
      const pending = getActiveOrders(this.commercialUserId).slice(0, 3);
      if (pending.length) await refreshOrderStatuses(this.commercialUserId, pending);
      this.activeOrders = getActiveOrders(this.commercialUserId).slice(0, 3);
    },
    orderStatusLabel(status) {
      return {
        Pending: this.$t('pending') || 'قيد الانتظار',
        Processing: this.$t('processing') || 'قيد التحضير',
        Ready: this.$t('ready') || 'جاهز',
      }[status] || this.$t('pending') || 'قيد الانتظار';
    },
    orderStatusIcon(status) {
      return { Processing: 'fire', Ready: 'bag-check-fill' }[status] || 'clock-history';
    },
    async shareTracking() {
      const result = await shareOrCopy(
        trackingUrl(this.commercialUserId, this.orderCode),
        `${this.restaurantName || ''} #${this.orderCode}`.trim()
      );
      if (result === 'copied') {
        this.shareState = 'copied';
        if (this.shareTimer) clearTimeout(this.shareTimer);
        this.shareTimer = setTimeout(() => (this.shareState = ''), 2500);
      } else if (result === 'failed') {
        this.showOrderError(trackingUrl(this.commercialUserId, this.orderCode));
      }
    },
    /** publicMenuMixin hook: the desktop cart panel never grows past the window bottom. */
    onNavLayout(offset) {
      if (!this.isDesktop || !this.$el || !this.$el.querySelector) return;
      const side = this.$el.querySelector('.po-side');
      if (!side) return;
      const room = window.innerHeight - Math.max(side.getBoundingClientRect().top, offset + 4) - 16;
      this.$el.style.setProperty('--po-panel-max', `${Math.max(320, room)}px`);
    },
    /** publicMenuMixin hook: bring back a cart left on this device. */
    onMenuLoaded() {
      this.restoreCart();
    },
    /** publicMenuMixin hook: re-price the cart after a background refresh. */
    onMenuRefreshed() {
      this.syncCartWithMenu();
    },
    async loadPaymentCapabilities() {
      try {
        const res = await HTTP.get(`PublicMenu/${this.commercialUserId}/payment-capabilities`);
        this.cardPaymentEnabled = res?.data?.data?.cardPaymentEnabled === true;
      } catch (e) {
        console.warn('loadPaymentCapabilities', e);
        this.cardPaymentEnabled = false;
      }
      if (!this.cardPaymentEnabled && this.paymentMethod === 'Card') {
        this.paymentMethod = 'Cash';
      }
    },
    restoreCart() {
      const saved = readJson(this.cartStorageKey);
      if (!Array.isArray(saved) || this.cartItems.length) return;
      const byId = new Map(this.items.map((i) => [i.id, i]));
      this.cartItems = saved
        .map((line) => {
          const item = byId.get(line.id);
          const quantity = Math.min(1000, Math.max(1, parseInt(line.quantity, 10) || 0));
          return item ? { id: item.id, name: item.name, price: unitPrice(item), quantity } : null;
        })
        .filter(Boolean);
    },
    /** Re-price cart lines from the current menu and drop items that were removed. */
    syncCartWithMenu() {
      const byId = new Map(this.items.map((i) => [i.id, i]));
      const next = [];
      this.cartItems.forEach((line) => {
        const item = byId.get(line.id);
        if (!item) return;
        line.name = item.name;
        line.price = unitPrice(item);
        next.push(line);
      });
      if (next.length !== this.cartItems.length) this.cartItems = next;
      if (!this.cartItems.length) this.sheetOpen = false;
    },
    showOrderError(message) {
      this.$bvToast.toast(
        message || this.$t('orderSubmitError') || 'حدث خطأ أثناء إرسال الطلب',
        { title: this.$t('error') || 'خطأ', variant: 'danger', solid: true }
      );
    },
    getCartQty(itemId) {
      const found = this.cartItems.find((c) => c.id === itemId);
      return found ? found.quantity : 0;
    },
    addToCart(item) {
      const existing = this.cartItems.find((c) => c.id === item.id);
      if (existing) {
        if (existing.quantity < 1000) existing.quantity++;
      } else {
        this.cartItems.push({ id: item.id, name: item.name, price: unitPrice(item), quantity: 1 });
      }
      this.bumpCart();
    },
    bumpCart() {
      this.cartBump = false;
      if (this.bumpTimer) clearTimeout(this.bumpTimer);
      this.$nextTick(() => {
        this.cartBump = true;
        this.bumpTimer = setTimeout(() => (this.cartBump = false), 350);
      });
    },
    decreaseItem(item) {
      const idx = this.cartItems.findIndex((c) => c.id === item.id);
      if (idx >= 0) this.decreaseQuantity(idx);
    },
    increaseQuantity(index) {
      if (this.cartItems[index].quantity < 1000) this.cartItems[index].quantity++;
    },
    decreaseQuantity(index) {
      if (this.cartItems[index].quantity > 1) {
        this.cartItems[index].quantity--;
      } else {
        this.cartItems.splice(index, 1);
        if (this.cartItems.length === 0) this.sheetOpen = false;
      }
    },
    focusFirstInvalid() {
      if (!this.isDesktop) this.sheetOpen = true;
      this.$nextTick(() => {
        const el = this.phoneError ? this.$refs.phone : this.addressError ? this.$refs.address : null;
        if (!el) return;
        el.focus({ preventScroll: true });
        // Scroll only the cart's own body, never the page behind it.
        const body = el.closest('.po-cart-body');
        if (body) {
          const delta = el.getBoundingClientRect().top - body.getBoundingClientRect().top;
          body.scrollTo({ top: body.scrollTop + delta - body.clientHeight / 3, behavior: 'smooth' });
        }
      });
    },
    async submitOrder() {
      if (this.cartItems.length === 0 || this.submitting) return;

      if (!this.acceptingOrders) {
        this.showOrderError(this.orderingUnavailableMessage || this.$t('restaurantOfflineForOrders'));
        return;
      }

      this.attempted = true;
      if (this.phoneError || this.addressError) {
        this.focusFirstInvalid();
        return;
      }

      try {
        this.submitting = true;

        let cardPaymentTransactionId = null;
        if (this.paymentMethod === 'Card') {
          if (!this.cardPaymentEnabled) {
            this.showOrderError(this.$t('noPaymentDeviceConfigured') || 'جهاز الدفع غير مُعد');
            return;
          }
          cardPaymentTransactionId = await this.processPublicCardPayment(this.cartTotal);
          if (!cardPaymentTransactionId) return;
        }

        const orderRequest = {
          PaymentMethod: this.paymentMethod,
          CardPaymentTransactionId: cardPaymentTransactionId,
          CustomerOrderItem: this.cartItems.map((item) => ({
            ItemId: item.id,
            Quantity: item.quantity,
          })),
          OrderType: this.orderType,
          DeliveryCustomerName: this.customerName || null,
          DeliveryPhoneNumber: this.customerPhone || null,
          DeliveryAddress: this.orderType === 'Delivery' ? this.deliveryAddress : null,
          Notes: this.orderNotes || null,
          OrderSubTotal: this.cartTotal,
          OrderTotalAfterDiscount: this.cartTotal,
        };

        const response = await HTTP.post(`PublicMenu/${this.commercialUserId}/order`, orderRequest);

        if (response.data && !response.data.errorStatus) {
          this.orderCode = response.data.data?.OrderCode || response.data.data?.orderCode || '';
          if (this.orderCode) {
            rememberOrder(this.commercialUserId, {
              code: this.orderCode,
              status: 'Pending',
              total: this.cartTotal,
            });
            this.activeOrders = getActiveOrders(this.commercialUserId).slice(0, 3);
          }
          writeJson(CUSTOMER_STORAGE_KEY, {
            name: this.customerName,
            phone: this.customerPhone,
            address: this.deliveryAddress,
          });
          this.sheetOpen = false;
          this.showSuccessModal = true;
        } else {
          this.showOrderError(response.data?.message);
        }
      } catch (err) {
        console.error('Error submitting order:', err);
        if (err.response?.status === 503) {
          this.acceptingOrders = false;
          this.orderingUnavailableMessage = err.response?.data?.message || '';
        }
        this.showOrderError(err.response?.data?.message);
      } finally {
        this.submitting = false;
      }
    },
    resetOrder() {
      this.cartItems = [];
      writeJson(this.cartStorageKey, null);
      this.orderNotes = '';
      this.paymentMethod = 'Cash';
      this.attempted = false;
      this.showSuccessModal = false;
      this.orderCode = '';
      this.shareState = '';
      this.sheetOpen = false;
    },
  },
};
</script>

<style scoped src="../assets/css/public-shop.css"></style>
<style src="../assets/css/public-shop-global.css"></style>
