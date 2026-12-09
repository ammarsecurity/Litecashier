<template>
  <div class="po os">
    <!-- Header (same as the order/menu pages) -->
    <header class="po-top">
      <div class="po-wrap os-wrap po-top-inner">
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
          <h1 class="po-title">{{ restaurantName || ($t('orderStatus') || 'حالة الطلب') }}</h1>
          <p class="os-sub">
            <b-icon icon="geo-alt" aria-hidden="true"></b-icon>
            {{ $t('trackOrder') || 'تتبع الطلب' }}
          </p>
        </div>
        <router-link :to="newOrderLink" class="os-top-link" :aria-label="$t('orderNow') || 'اطلب الآن'">
          <b-icon icon="bag-plus" aria-hidden="true"></b-icon>
          <span class="os-top-link-text">{{ $t('orderNow') || 'اطلب الآن' }}</span>
        </router-link>
      </div>
    </header>

    <main class="po-wrap os-wrap os-main">
      <!-- ========== Search ========== -->
      <template v-if="!order">
        <section class="os-card os-search">
          <div class="os-search-icon" aria-hidden="true">
            <b-icon icon="receipt-cutoff"></b-icon>
          </div>
          <h2 class="os-h2">{{ $t('searchOrder') || 'بحث عن الطلب' }}</h2>
          <p class="po-muted">{{ $t('enterOrderCodeToCheck') || 'أدخل كود الطلب للتحقق من حالته' }}</p>

          <form class="os-search-form" @submit.prevent="searchOrder">
            <label class="os-sr" for="os-code">{{ $t('enterOrderCode') || 'أدخل كود الطلب' }}</label>
            <input
              id="os-code"
              v-model="orderCodeInput"
              type="text"
              inputmode="numeric"
              autocomplete="off"
              dir="ltr"
              class="po-input os-code-input"
              :class="{ 'po-input--error': error }"
              :placeholder="$t('enterOrderCode') || 'أدخل كود الطلب'"
              autofocus
            />
            <button
              type="submit"
              class="po-btn po-btn--primary po-btn--block"
              :disabled="loading || !orderCodeInput.trim()"
            >
              <b-spinner v-if="loading" small></b-spinner>
              <template v-else>
                <b-icon icon="search" aria-hidden="true"></b-icon>
                {{ $t('trackOrder') || 'تتبع الطلب' }}
              </template>
            </button>
          </form>

          <div v-if="error && !loading" class="os-alert" role="alert">
            <b-icon icon="exclamation-circle-fill" aria-hidden="true"></b-icon>
            <span>{{ error }}</span>
          </div>
          <p v-else class="os-hint">
            <b-icon icon="info-circle" aria-hidden="true"></b-icon>
            {{ $t('orderCodeOnReceipt') || 'ستجد كود الطلب على الفاتورة' }}
          </p>
        </section>

        <!-- Orders placed from this device -->
        <section v-if="myOrders.length" class="os-my">
          <div class="os-section-head">
            <h3 class="os-h3">{{ $t('myOrders') || 'طلباتي' }}</h3>
            <span class="os-section-sub">{{ $t('myOrdersHint') || 'الطلبات التي أرسلتها من هذا الجهاز' }}</span>
          </div>
          <button
            v-for="o in myOrders"
            :key="o.code"
            type="button"
            class="po-track os-my-order"
            :class="'po-track--' + String(o.status || 'Pending').toLowerCase()"
            @click="openMyOrder(o.code)"
          >
            <span class="po-track-icon" aria-hidden="true">
              <b-icon :icon="myOrderIcon(o.status)"></b-icon>
            </span>
            <span class="po-track-text">
              <strong><bdi dir="ltr">#{{ o.code }}</bdi></strong>
              <span>{{ orderStatusLabel(o.status) }}</span>
            </span>
            <span class="os-my-date">{{ formatMyOrderDate(o.at) }}</span>
            <b-icon icon="chevron-left" class="os-chev" aria-hidden="true"></b-icon>
          </button>
        </section>
      </template>

      <!-- ========== Result ========== -->
      <template v-else>
        <!-- Status -->
        <section class="os-card os-status" :class="statusHeroClass" aria-live="polite">
          <div class="os-status-icon" aria-hidden="true">
            <b-icon :icon="statusIcon"></b-icon>
          </div>
          <div class="os-status-body">
            <p class="os-status-label">{{ $t('currentStatus') || 'الحالة الحالية' }}</p>
            <h2 class="os-status-text">{{ statusText }}</h2>
            <p v-if="statusHint" class="os-status-hint">{{ statusHint }}</p>
          </div>

          <ol v-if="!isCancelled" class="os-steps" :style="{ '--os-p': timelineProgress }">
            <li
              v-for="(step, idx) in statusSteps"
              :key="step.key"
              class="os-step"
              :class="{ 'os-step--done': step.done, 'os-step--active': step.active }"
            >
              <span class="os-step-dot">
                <b-icon v-if="step.done" icon="check-lg" aria-hidden="true"></b-icon>
                <span v-else>{{ idx + 1 }}</span>
              </span>
              <span class="os-step-label">{{ step.label }}</span>
            </li>
          </ol>

          <p v-if="isLive" class="os-live">
            <span class="os-live-dot" aria-hidden="true"></span>
            {{ $t('liveUpdates') || 'يتحدث تلقائياً' }}
          </p>
        </section>

        <!-- Order details -->
        <section class="os-card os-order">
          <div class="os-order-top">
            <div class="os-order-id">
              <span class="os-label">{{ $t('orderNumber') || 'رقم الطلب' }}</span>
              <bdi class="os-order-code" dir="ltr">#{{ order.orderCode }}</bdi>
            </div>
            <div v-if="order.dailySequenceNumber" class="os-daily">
              <span class="os-label">{{ $t('yourOrder') || 'طلبك' }}</span>
              <strong>{{ order.dailySequenceNumber }}</strong>
            </div>
          </div>

          <div class="os-meta">
            <span v-if="formattedTime" class="os-chip">
              <b-icon icon="clock" aria-hidden="true"></b-icon>
              {{ formattedTime }}
            </span>
            <span v-if="order.orderType" class="os-chip">
              <b-icon :icon="getOrderTypeIcon(order.orderType)" aria-hidden="true"></b-icon>
              {{ getOrderTypeText(order.orderType) }}
            </span>
            <span v-if="order.tableNumber" class="os-chip">
              <b-icon icon="grid-3x3-gap" aria-hidden="true"></b-icon>
              {{ $t('table') || 'طاولة' }} {{ order.tableNumber }}
            </span>
            <span v-if="order.paymentStatus" class="os-chip" :class="paymentChipClass">
              <b-icon :icon="getPaymentStatusIcon(order.paymentStatus)" aria-hidden="true"></b-icon>
              {{ getPaymentStatusText(order.paymentStatus) }}
            </span>
          </div>

          <!-- Items -->
          <div v-if="order.items && order.items.length" class="os-items">
            <h3 class="os-h3">
              {{ $t('orderItems') || 'عناصر الطلب' }}
              <span class="os-count">{{ order.itemsCount }}</span>
            </h3>
            <ul class="os-items-list">
              <li v-for="item in order.items" :key="item.id" class="os-item">
                <span class="os-item-qty">{{ item.quantity }}×</span>
                <span class="os-item-name">{{ item.itemName }}</span>
                <span class="os-item-price">{{ formatPrice(item.total) }}</span>
              </li>
            </ul>
          </div>

          <div class="os-total">
            <span>{{ $t('orderTotal') || 'المجموع' }}</span>
            <strong>{{ formattedTotal }} <small>د.ع</small></strong>
          </div>

          <!-- Delivery -->
          <div v-if="order.orderType === 'Delivery' && order.deliveryStatus" class="os-box">
            <span class="os-badge" :class="getDeliveryStatusClass(order.deliveryStatus)">
              <b-icon icon="truck" aria-hidden="true"></b-icon>
              {{ getDeliveryStatusText(order.deliveryStatus) }}
            </span>
            <p v-if="order.deliveryDriver" class="os-box-line">
              <b-icon icon="person" aria-hidden="true"></b-icon>
              {{ $t('driverName') || 'السائق' }}: {{ order.deliveryDriver.name }}
            </p>
          </div>

          <!-- Notes -->
          <div v-if="order.notes" class="os-box os-notes">
            <b-icon icon="chat-left-text" aria-hidden="true"></b-icon>
            <p>{{ order.notes }}</p>
          </div>
        </section>

        <!-- Actions -->
        <div class="os-actions">
          <button type="button" class="po-btn po-btn--primary po-btn--block" @click="shareTracking">
            <b-icon :icon="shareState === 'copied' ? 'check2' : 'share'" aria-hidden="true"></b-icon>
            {{ shareState === 'copied'
              ? ($t('linkCopied') || 'تم نسخ الرابط')
              : ($t('shareTrackingLink') || 'مشاركة رابط التتبع') }}
          </button>
          <div class="os-actions-row">
            <button type="button" class="po-btn po-btn--ghost" @click="resetSearch">
              <b-icon icon="search" aria-hidden="true"></b-icon>
              {{ $t('searchAnotherOrder') || 'بحث عن طلب آخر' }}
            </button>
            <router-link :to="newOrderLink" class="po-btn po-btn--ghost">
              <b-icon icon="bag-plus" aria-hidden="true"></b-icon>
              {{ $t('newOrder') || 'طلب جديد' }}
            </router-link>
          </div>
        </div>
      </template>
    </main>

    <footer class="po-footer">
      <span>{{ restaurantName }}</span>
      <span class="po-footer-brand">Lite Casher</span>
    </footer>
  </div>
</template>

<script>
import { HTTP } from '../http/api.js';
import { formatBusinessDateTime } from '../utils/formatBusinessDateTime.js';
import { initialOf } from '../utils/publicMenu.js';
import {
  getMyOrders,
  rememberOrder,
  refreshOrderStatuses,
  trackingUrl,
  shareOrCopy,
} from '../utils/myOrders.js';

const STATUS_ORDER = ['Pending', 'Processing', 'Ready', 'Completed'];

export default {
  name: 'OrderStatusView',
  data() {
    return {
      orderCodeInput: '',
      order: null,
      loading: false,
      error: null,
      refreshInterval: null,
      previousStatus: null,
      restaurantName: '',
      restaurantLogo: '',
      logoError: false,
      commercialUserId: null,
      myOrders: [],
      shareState: '',
    };
  },
  computed: {
    newOrderLink() {
      return `/order/${this.commercialUserId}`;
    },
    /** Still changing: keep the "updating live" pill visible. */
    isLive() {
      const s = this.order?.orderStatus;
      return !!s && s !== 'Completed' && s !== 'Cancelled';
    },
    isCancelled() {
      return this.order?.orderStatus === 'Cancelled';
    },
    statusText() {
      if (!this.order) return '';
      const map = {
        Pending: this.$t('orderStatusPending') || 'قيد الانتظار',
        Processing: this.$t('orderStatusProcessing') || 'قيد التحضير',
        Ready: this.$t('orderStatusReady') || 'جاهز',
        Completed: this.$t('orderStatusCompleted') || 'مكتمل',
        Cancelled: this.$t('cancelled') || 'ملغي',
      };
      return map[this.order.orderStatus] || this.order.orderStatus;
    },
    statusHint() {
      const hints = {
        Pending: this.$t('statusHintPending') || 'تم استلام طلبك وسيبدأ التحضير قريباً',
        Processing: this.$t('statusHintProcessing') || 'المطبخ يحضّر طلبك الآن',
        Ready: this.$t('statusHintReady') || 'طلبك جاهز للاستلام!',
        Completed: this.$t('statusHintCompleted') || 'تم تسليم الطلب — بالعافية',
        Cancelled: this.$t('statusHintCancelled') || 'تم إلغاء هذا الطلب',
      };
      return hints[this.order?.orderStatus] || '';
    },
    statusIcon() {
      const icons = {
        Pending: 'clock-history',
        Processing: 'gear-fill',
        Ready: 'bag-check-fill',
        Completed: 'check-circle-fill',
        Cancelled: 'x-circle-fill',
      };
      return icons[this.order?.orderStatus] || 'receipt';
    },
    statusHeroClass() {
      return `os-status--${(this.order?.orderStatus || 'pending').toLowerCase()}`;
    },
    paymentChipClass() {
      const s = this.order?.paymentStatus;
      if (s === 'Paid') return 'os-chip--paid';
      if (s === 'Refunded') return 'os-chip--refunded';
      return 'os-chip--pending-pay';
    },
    statusSteps() {
      const current = this.order?.orderStatus || 'Pending';
      const currentIdx = STATUS_ORDER.indexOf(current);
      return STATUS_ORDER.map((key, idx) => ({
        key,
        label: {
          Pending: this.$t('orderStatusPending') || 'انتظار',
          Processing: this.$t('orderStatusProcessing') || 'تحضير',
          Ready: this.$t('orderStatusReady') || 'جاهز',
          Completed: this.$t('orderStatusCompleted') || 'مكتمل',
        }[key],
        done: currentIdx > idx || current === 'Completed',
        active: current === key,
      }));
    },
    timelineProgress() {
      const current = this.order?.orderStatus || 'Pending';
      const idx = STATUS_ORDER.indexOf(current);
      if (idx < 0) return 0;
      return idx / (STATUS_ORDER.length - 1);
    },
    formattedTime() {
      if (!this.order?.insertDate) return '';
      return formatBusinessDateTime(this.order.insertDate);
    },
    formattedTotal() {
      if (!this.order?.total) return '0';
      return this.formatPrice(this.order.total);
    },
  },
  mounted() {
    this.commercialUserId = parseInt(this.$route.params.commercialUserId, 10);

    if (this.$route.params.orderCode) {
      this.orderCodeInput = this.$route.params.orderCode;
      this.searchOrder();
    }

    this.loadRestaurantInfo();
    document.documentElement.classList.add('public-shop-page');
    this.loadMyOrders();
  },
  beforeDestroy() {
    this.stopAutoRefresh();
    if (this.shareTimer) clearTimeout(this.shareTimer);
    document.documentElement.classList.remove('public-shop-page');
  },
  methods: {
    initialOf,
    async searchOrder() {
      if (!this.orderCodeInput.trim()) {
        this.error = this.$t('enterOrderCode') || 'يرجى إدخال كود الطلب';
        return;
      }

      this.loading = true;
      this.error = null;
      this.previousStatus = this.order?.orderStatus;

      try {
        const response = await HTTP.get(
          `PublicMenu/${this.commercialUserId}/order-status/${this.orderCodeInput.trim()}`
        );

        if (response.data && !response.data.errorStatus && response.data.data) {
          this.order = response.data.data;
          this.rememberCurrentOrder();
          this.syncUrlWithOrder();
          this.startAutoRefresh();

          if (this.previousStatus && this.previousStatus !== this.order.orderStatus) {
            this.playNotificationSound();
          }
        } else {
          this.error = response.data?.message || this.$t('orderNotFound') || 'الطلب غير موجود';
          this.order = null;
          this.stopAutoRefresh();
        }
      } catch (err) {
        console.error('Error fetching order status:', err);
        this.error = err.response?.data?.message || this.$t('orderNotFound') || 'الطلب غير موجود';
        this.order = null;
        this.stopAutoRefresh();
      } finally {
        this.loading = false;
      }
    },
    async fetchOrderStatus() {
      if (!this.order || !this.orderCodeInput.trim()) return;

      try {
        const response = await HTTP.get(
          `PublicMenu/${this.commercialUserId}/order-status/${this.orderCodeInput.trim()}`
        );

        if (response.data && !response.data.errorStatus && response.data.data) {
          const oldStatus = this.order.orderStatus;
          this.order = response.data.data;
          this.rememberCurrentOrder();

          if (oldStatus !== this.order.orderStatus) {
            this.playNotificationSound();
          }
        }
      } catch (err) {
        console.error('Error refreshing order status:', err);
      }
    },
    startAutoRefresh() {
      this.stopAutoRefresh();
      this.refreshInterval = setInterval(() => this.fetchOrderStatus(), 10000);
    },
    stopAutoRefresh() {
      if (this.refreshInterval) {
        clearInterval(this.refreshInterval);
        this.refreshInterval = null;
      }
    },
    rememberCurrentOrder() {
      if (!this.order || !this.order.orderCode) return;
      rememberOrder(this.commercialUserId, {
        code: this.order.orderCode,
        status: this.order.orderStatus,
        total: this.order.total,
      });
    },
    /** Put the order code in the address bar so the page can be bookmarked or shared. */
    syncUrlWithOrder() {
      const code = this.order?.orderCode;
      if (!code || this.$route.params.orderCode === code) return;
      this.$router
        .replace({
          name: 'orderStatus',
          params: { commercialUserId: String(this.commercialUserId), orderCode: code },
        })
        .catch(() => {});
    },
    async loadMyOrders() {
      this.myOrders = getMyOrders(this.commercialUserId);
      if (!this.myOrders.length) return;
      this.myOrders = await refreshOrderStatuses(this.commercialUserId, this.myOrders.slice(0, 5));
    },
    openMyOrder(code) {
      this.orderCodeInput = code;
      this.searchOrder();
    },
    orderStatusLabel(status) {
      return {
        Pending: this.$t('orderStatusPending') || 'قيد الانتظار',
        Processing: this.$t('orderStatusProcessing') || 'قيد التحضير',
        Ready: this.$t('orderStatusReady') || 'جاهز',
        Completed: this.$t('orderStatusCompleted') || 'مكتمل',
        Cancelled: this.$t('cancelled') || 'ملغي',
      }[status] || status || '';
    },
    myOrderIcon(status) {
      return {
        Pending: 'clock-history',
        Processing: 'fire',
        Ready: 'bag-check-fill',
        Completed: 'check2-circle',
        Cancelled: 'x-circle',
      }[status] || 'receipt';
    },
    formatMyOrderDate(at) {
      if (!at) return '';
      try {
        return new Intl.DateTimeFormat(this.$i18n?.locale === 'en' ? 'en-GB' : 'ar-IQ', {
          day: 'numeric',
          month: 'short',
          hour: 'numeric',
          minute: '2-digit',
        }).format(new Date(at));
      } catch (e) {
        return '';
      }
    },
    async shareTracking() {
      const code = this.order?.orderCode;
      if (!code) return;
      const result = await shareOrCopy(
        trackingUrl(this.commercialUserId, code),
        `${this.restaurantName || ''} #${code}`.trim()
      );
      if (result === 'copied') {
        this.shareState = 'copied';
        if (this.shareTimer) clearTimeout(this.shareTimer);
        this.shareTimer = setTimeout(() => (this.shareState = ''), 2500);
      }
    },
    resetSearch() {
      this.myOrders = getMyOrders(this.commercialUserId);
      this.order = null;
      this.orderCodeInput = '';
      this.error = null;
      this.stopAutoRefresh();
      this.previousStatus = null;
    },
    async loadRestaurantInfo() {
      try {
        const response = await HTTP.get(`PublicMenu/${this.commercialUserId}`);
        if (response.data && !response.data.errorStatus && response.data.data) {
          this.restaurantName = response.data.data.restaurantName;
          this.restaurantLogo = response.data.data.logo;
        }
      } catch (err) {
        console.error('Error loading restaurant info:', err);
      }
    },
    formatPrice(price) {
      if (!price) return '0';
      return parseFloat(price).toLocaleString('ar-IQ');
    },
    getOrderTypeIcon(type) {
      return { DineIn: 'house-door', Takeaway: 'bag', Delivery: 'truck' }[type] || 'cart';
    },
    getOrderTypeText(type) {
      return {
        DineIn: this.$t('dineIn') || 'داخلي',
        Takeaway: this.$t('takeaway') || 'طلب خارجي',
        Delivery: this.$t('delivery') || 'توصيل',
      }[type] || type;
    },
    getPaymentStatusIcon(status) {
      return { Pending: 'clock', Paid: 'check-circle', Refunded: 'arrow-counterclockwise' }[status] || 'clock';
    },
    getPaymentStatusText(status) {
      return {
        Pending: this.$t('pending') || 'قيد الانتظار',
        Paid: this.$t('paid') || 'مدفوع',
        Refunded: this.$t('refunded') || 'مسترد',
      }[status] || status;
    },
    getDeliveryStatusClass(status) {
      return {
        Pending: 'os-delivery--pending',
        InTransit: 'os-delivery--transit',
        Delivered: 'os-delivery--done',
        Failed: 'os-delivery--fail',
      }[status] || '';
    },
    getDeliveryStatusText(status) {
      return {
        Pending: this.$t('pending') || 'قيد الانتظار',
        InTransit: this.$t('inTransit') || 'قيد التوصيل',
        Delivered: this.$t('delivered') || 'تم التوصيل',
        Failed: this.$t('failed') || 'فشل التوصيل',
      }[status] || status;
    },
    playNotificationSound() {
      try {
        const audio = new Audio(require('../assets/beep.mp3'));
        audio.volume = 0.5;
        audio.play().catch(() => {});
      } catch {
        /* optional */
      }
    },
  },
};
</script>

<style scoped src="../assets/css/public-shop.css"></style>
<style src="../assets/css/public-shop-global.css"></style>

<style scoped>
.os {
  display: flex;
  flex-direction: column;
}

.os-wrap {
  max-width: 620px;
}

.os-main {
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 1rem;
  padding-block: 1.25rem 0.5rem;
}

.os-sr {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip: rect(0 0 0 0);
  white-space: nowrap;
}

/* ---------- Header extras ---------- */
.os-sub {
  margin: 0.25rem 0 0;
  display: inline-flex;
  align-items: center;
  gap: 0.35rem;
  font-size: 0.8125rem;
  font-weight: 700;
  color: var(--po-muted);
}

.os-top-link {
  margin-inline-start: auto;
  flex-shrink: 0;
  display: inline-flex;
  align-items: center;
  gap: 0.4rem;
  min-height: 42px;
  padding: 0.5rem 0.9rem;
  border-radius: 12px;
  background: var(--po-accent-soft);
  color: var(--po-accent);
  font-size: 0.875rem;
  font-weight: 800;
  text-decoration: none;
  transition: background 0.15s;
}

.os-top-link:hover {
  color: var(--po-accent);
  text-decoration: none;
  background: color-mix(in srgb, var(--po-accent) 15%, #ffffff);
}

/* ---------- Cards ---------- */
.os-card {
  background: var(--po-surface);
  border: 1px solid var(--po-border);
  border-radius: 20px;
  box-shadow: var(--po-shadow-sm);
  padding: 1.25rem;
}

.os-h2 {
  margin: 0 0 0.25rem;
  font-size: 1.2rem;
  font-weight: 800;
}

.os-h3 {
  margin: 0;
  display: flex;
  align-items: center;
  gap: 0.5rem;
  font-size: 1rem;
  font-weight: 800;
}

.os-label {
  display: block;
  font-size: 0.75rem;
  font-weight: 700;
  color: var(--po-muted);
}

/* ---------- Search ---------- */
.os-search {
  text-align: center;
  padding-block: 1.75rem 1.5rem;
}

.os-search-icon {
  width: 64px;
  height: 64px;
  margin: 0 auto 0.85rem;
  border-radius: 20px;
  background: var(--po-accent-soft);
  color: var(--po-accent);
  display: grid;
  place-items: center;
  font-size: 1.75rem;
}

.os-search-form {
  margin-top: 1.25rem;
  display: flex;
  flex-direction: column;
  gap: 0.65rem;
}

.os-code-input {
  min-height: 56px;
  text-align: center;
  font-size: 1.35rem;
  font-weight: 800;
  letter-spacing: 0.12em;
}

.os-code-input::placeholder {
  font-size: 1rem;
  font-weight: 600;
  letter-spacing: 0;
  color: #9ca3af;
}

.os-hint,
.os-alert {
  margin: 0.85rem 0 0;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 0.4rem;
  font-size: 0.8125rem;
  font-weight: 600;
  color: var(--po-muted);
}

.os-alert {
  padding: 0.65rem 0.85rem;
  border-radius: 12px;
  background: color-mix(in srgb, var(--po-danger) 8%, #ffffff);
  color: var(--po-danger);
  font-weight: 700;
}

/* ---------- My orders ---------- */
.os-my {
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
}

.os-section-head {
  display: flex;
  flex-direction: column;
  padding-inline: 0.25rem;
  margin-bottom: 0.15rem;
}

.os-section-sub {
  font-size: 0.8125rem;
  color: var(--po-muted);
}

.os-my-order {
  width: 100%;
  font-family: inherit;
  text-align: start;
}

.os-my-order.po-track--completed {
  --po-track: var(--po-muted);
}

.os-my-order.po-track--cancelled {
  --po-track: var(--po-danger);
}

.os-my-date {
  flex-shrink: 0;
  font-size: 0.75rem;
  font-weight: 600;
  color: var(--po-muted);
}

.os-chev {
  flex-shrink: 0;
  color: var(--po-muted);
}

[dir='ltr'] .os-chev {
  transform: scaleX(-1);
}

/* ---------- Status ---------- */
.os-status {
  --os-tone: var(--po-accent);
  text-align: center;
  padding-block: 1.75rem 1.25rem;
  background:
    radial-gradient(120% 70% at 50% 0%, color-mix(in srgb, var(--os-tone) 10%, transparent), transparent 70%),
    var(--po-surface);
  border-color: color-mix(in srgb, var(--os-tone) 22%, var(--po-border));
}

.os-status--processing {
  --os-tone: #d97706;
}

.os-status--ready,
.os-status--completed {
  --os-tone: var(--po-success);
}

.os-status--cancelled {
  --os-tone: var(--po-danger);
}

.os-status-icon {
  width: 76px;
  height: 76px;
  margin: 0 auto 0.85rem;
  border-radius: 50%;
  background: var(--os-tone);
  color: #fff;
  display: grid;
  place-items: center;
  font-size: 2rem;
  box-shadow: 0 10px 24px color-mix(in srgb, var(--os-tone) 30%, transparent);
}

.os-status--pending .os-status-icon,
.os-status--processing .os-status-icon,
.os-status--ready .os-status-icon {
  animation: os-ring 2.2s infinite;
}

@keyframes os-ring {
  0% { box-shadow: 0 0 0 0 color-mix(in srgb, var(--os-tone) 35%, transparent); }
  70% { box-shadow: 0 0 0 14px transparent; }
  100% { box-shadow: 0 0 0 0 transparent; }
}

.os-status-label {
  margin: 0;
  font-size: 0.75rem;
  font-weight: 700;
  color: var(--po-muted);
}

.os-status .os-status-text {
  margin: 0.1rem 0 0;
  font-size: 1.6rem;
  font-weight: 800;
  color: var(--os-tone) !important;
}

.os-status-hint {
  margin: 0.35rem auto 0;
  max-width: 36ch;
  font-size: 0.9375rem;
  line-height: 1.6;
  color: var(--po-muted);
}

/* Stepper */
.os-steps {
  position: relative;
  list-style: none;
  margin: 1.5rem 0 0;
  padding: 0;
  display: grid;
  grid-template-columns: repeat(4, 1fr);
}

.os-steps::before,
.os-steps::after {
  content: '';
  position: absolute;
  top: 15px;
  inset-inline-start: 12.5%;
  height: 3px;
  border-radius: 3px;
}

.os-steps::before {
  inset-inline-end: 12.5%;
  background: var(--po-border);
}

.os-steps::after {
  width: calc(75% * var(--os-p, 0));
  background: var(--os-tone);
  transition: width 0.6s var(--po-ease);
}

.os-step {
  position: relative;
  z-index: 1;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 0.4rem;
}

.os-step-dot {
  width: 32px;
  height: 32px;
  border-radius: 50%;
  display: grid;
  place-items: center;
  background: var(--po-surface);
  border: 2px solid var(--po-border);
  color: var(--po-muted);
  font-size: 0.8125rem;
  font-weight: 800;
  transition: background 0.3s, border-color 0.3s, color 0.3s;
}

.os-step--done .os-step-dot {
  background: var(--os-tone);
  border-color: var(--os-tone);
  color: #fff;
}

.os-step--active .os-step-dot {
  border-color: var(--os-tone);
  color: var(--os-tone);
  box-shadow: 0 0 0 4px color-mix(in srgb, var(--os-tone) 15%, transparent);
}

.os-step--done.os-step--active .os-step-dot {
  color: #fff;
}

.os-step-label {
  font-size: 0.75rem;
  font-weight: 700;
  color: var(--po-muted);
  text-align: center;
}

.os-step--done .os-step-label,
.os-step--active .os-step-label {
  color: var(--po-text);
}

.os-live {
  margin: 1.25rem 0 0;
  display: inline-flex;
  align-items: center;
  gap: 0.45rem;
  padding: 0.3rem 0.75rem;
  border-radius: 999px;
  background: var(--po-bg);
  font-size: 0.75rem;
  font-weight: 700;
  color: var(--po-muted);
}

.os-live-dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: var(--po-success);
  animation: os-blink 1.6s infinite;
}

@keyframes os-blink {
  50% { opacity: 0.3; }
}

/* ---------- Order details ---------- */
.os-order {
  display: flex;
  flex-direction: column;
  gap: 1rem;
}

.os-order-top {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 1rem;
}

.os-order-code {
  display: block;
  font-size: 1.35rem;
  font-weight: 800;
  letter-spacing: 0.04em;
  unicode-bidi: isolate;
}

.os-daily {
  flex-shrink: 0;
  min-width: 64px;
  padding: 0.4rem 0.75rem;
  border-radius: 14px;
  background: var(--po-accent-soft);
  text-align: center;
}

.os-daily strong {
  display: block;
  font-size: 1.35rem;
  font-weight: 800;
  line-height: 1.2;
  color: var(--po-accent);
}

.os-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 0.4rem;
}

.os-chip {
  display: inline-flex;
  align-items: center;
  gap: 0.35rem;
  padding: 0.3rem 0.7rem;
  border-radius: 999px;
  background: var(--po-bg);
  border: 1px solid var(--po-border);
  font-size: 0.8125rem;
  font-weight: 700;
  color: var(--po-text);
}

.os-chip--paid {
  background: color-mix(in srgb, var(--po-success) 9%, #ffffff);
  border-color: color-mix(in srgb, var(--po-success) 30%, #ffffff);
  color: var(--po-success);
}

.os-chip--pending-pay {
  background: #fffbeb;
  border-color: #fde68a;
  color: #b45309;
}

.os-chip--refunded {
  background: color-mix(in srgb, var(--po-danger) 7%, #ffffff);
  border-color: color-mix(in srgb, var(--po-danger) 25%, #ffffff);
  color: var(--po-danger);
}

.os-count {
  min-width: 22px;
  height: 22px;
  padding-inline: 0.4rem;
  border-radius: 999px;
  background: var(--po-bg);
  display: inline-grid;
  place-items: center;
  font-size: 0.75rem;
  color: var(--po-muted);
}

.os-items-list {
  list-style: none;
  margin: 0.5rem 0 0;
  padding: 0;
}

.os-item {
  display: flex;
  align-items: baseline;
  gap: 0.6rem;
  padding: 0.65rem 0;
  border-bottom: 1px dashed var(--po-border);
  font-size: 0.9375rem;
}

.os-item:last-child {
  border-bottom: 0;
}

.os-item-qty {
  flex-shrink: 0;
  min-width: 2.2em;
  font-weight: 800;
  color: var(--po-accent);
}

.os-item-name {
  flex: 1;
  min-width: 0;
  font-weight: 600;
  overflow-wrap: anywhere;
}

.os-item-price {
  flex-shrink: 0;
  font-weight: 700;
  color: var(--po-muted);
  font-variant-numeric: tabular-nums;
}

.os-total {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 0.85rem 1rem;
  border-radius: 14px;
  background: var(--po-bg);
  font-weight: 700;
}

.os-total strong {
  font-size: 1.25rem;
  font-weight: 800;
  font-variant-numeric: tabular-nums;
}

.os-total small {
  font-size: 0.8125rem;
  font-weight: 700;
  color: var(--po-muted);
}

.os-box {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 0.4rem;
  padding: 0.85rem 1rem;
  border-radius: 14px;
  border: 1px solid var(--po-border);
}

.os-box-line {
  margin: 0;
  display: inline-flex;
  align-items: center;
  gap: 0.4rem;
  font-size: 0.875rem;
  font-weight: 600;
}

.os-badge {
  display: inline-flex;
  align-items: center;
  gap: 0.4rem;
  padding: 0.3rem 0.75rem;
  border-radius: 999px;
  background: var(--po-accent-soft);
  color: var(--po-accent);
  font-size: 0.8125rem;
  font-weight: 800;
}

.os-delivery--transit {
  background: #fffbeb;
  color: #b45309;
}

.os-delivery--done {
  background: color-mix(in srgb, var(--po-success) 9%, #ffffff);
  color: var(--po-success);
}

.os-delivery--fail {
  background: color-mix(in srgb, var(--po-danger) 8%, #ffffff);
  color: var(--po-danger);
}

.os-notes {
  flex-direction: row;
  align-items: flex-start;
  gap: 0.6rem;
  background: var(--po-bg);
  border-color: transparent;
  color: var(--po-muted);
}

.os-notes p {
  margin: 0;
  font-size: 0.875rem;
  line-height: 1.6;
  white-space: pre-line;
  color: var(--po-text);
}

/* ---------- Actions ---------- */
.os-actions {
  display: flex;
  flex-direction: column;
  gap: 0.6rem;
}

.os-actions-row {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 0.6rem;
}

.os-actions-row .po-btn {
  font-size: 0.9375rem;
  padding-inline: 0.75rem;
}

.os-actions-row .po-btn:hover {
  color: var(--po-text);
  text-decoration: none;
  border-color: color-mix(in srgb, var(--po-accent) 35%, var(--po-border));
}

@media (max-width: 420px) {
  .os-top-link-text {
    display: none;
  }

  .os-top-link {
    padding-inline: 0.7rem;
  }

  .os-card {
    padding: 1rem;
  }
}

@media (min-width: 768px) {
  .os-main {
    padding-top: 2rem;
  }
}

@media (prefers-reduced-motion: reduce) {
  .os-status-icon,
  .os-live-dot {
    animation: none !important;
  }

  .os-steps::after {
    transition: none;
  }
}
</style>
