<template>
  <div>
    <AppHeader />

    <div class="main-content-wrapper">
      <div class="app-page-container">
        <div class="app-page-content online-sync-page">
          <!-- Header -->
          <div class="users-header-section">
            <div class="users-header-content app-header-row">
              <div class="header-title-wrapper">
                <div class="header-icon-wrapper">
                  <b-icon icon="globe2" class="header-icon"></b-icon>
                </div>
                <div>
                  <h1 class="users-page-title">{{ $t("onlineSyncTitle") }}</h1>
                  <p class="header-subtitle">{{ $t("onlineSyncDescription") }}</p>
                </div>
              </div>

              <div class="app-header-actions">
                <button type="button" class="btn-refresh" @click="loadAll" :disabled="loading">
                  <b-icon icon="arrow-clockwise" class="button-icon" :class="{ spinning: loading }"></b-icon>
                  <span class="button-text">{{ $t("refresh") }}</span>
                </button>
                <button
                  v-if="showClient"
                  type="button"
                  class="users-add-button"
                  @click="syncNow"
                  :disabled="syncing || client.isSyncInProgress || !client.configured || !client.isEnabled"
                >
                  <b-spinner small v-if="syncing || client.isSyncInProgress" class="me-2"></b-spinner>
                  <b-icon v-else icon="arrow-repeat" class="button-icon"></b-icon>
                  <span class="button-text">{{ $t("onlineSyncNow") }}</span>
                </button>
              </div>
            </div>
          </div>

          <div v-if="loaded && !showClient && !showServer" class="app-section-card">
            <div class="app-section-body os-empty">
              <b-icon icon="info-circle"></b-icon>
              <span>{{ $t("onlineSyncNotAvailable") }}</span>
            </div>
          </div>

          <!-- ============ Local install: connect to the cloud ============ -->
          <template v-if="showClient">
            <div class="app-overview-grid">
              <div class="app-overview-stat">
                <span class="app-overview-stat-icon" :class="clientConnectionTone">
                  <b-icon :icon="client.isConnected ? 'wifi' : 'wifi-off'"></b-icon>
                </span>
                <div>
                  <div class="app-overview-stat-value">{{ clientConnectionLabel }}</div>
                  <div class="app-overview-stat-label">{{ $t("onlineSyncCloudConnection") }}</div>
                </div>
              </div>
              <div class="app-overview-stat">
                <span class="app-overview-stat-icon app-overview-stat-icon--info">
                  <b-icon icon="clock-history"></b-icon>
                </span>
                <div>
                  <div class="app-overview-stat-value">{{ formatDate(client.lastConnectedAt) }}</div>
                  <div class="app-overview-stat-label">{{ $t("onlineSyncLastContact") }}</div>
                </div>
              </div>
              <div class="app-overview-stat">
                <span class="app-overview-stat-icon app-overview-stat-icon--primary">
                  <b-icon icon="journal-richtext"></b-icon>
                </span>
                <div>
                  <div class="app-overview-stat-value">{{ formatDate(client.lastMenuPushAt) }}</div>
                  <div class="app-overview-stat-label">{{ $t("onlineSyncLastMenuPush") }}</div>
                </div>
              </div>
              <div class="app-overview-stat">
                <span class="app-overview-stat-icon app-overview-stat-icon--success">
                  <b-icon icon="bag-check-fill"></b-icon>
                </span>
                <div>
                  <div class="app-overview-stat-value">{{ client.ordersImportedCount || 0 }}</div>
                  <div class="app-overview-stat-label">{{ $t("onlineSyncOrdersReceived") }}</div>
                </div>
              </div>
            </div>

            <div class="app-section-card os-card">
              <div class="app-section-header">
                <div class="app-section-title-wrap">
                  <div class="app-section-icon-wrap">
                    <b-icon icon="hdd-network-fill"></b-icon>
                  </div>
                  <div>
                    <h3 class="app-section-title">{{ $t("onlineSyncClientTitle") }}</h3>
                    <p class="app-section-subtitle">{{ $t("onlineSyncClientHint") }}</p>
                  </div>
                </div>
              </div>

              <div class="app-section-body">
                <form class="os-form" @submit.prevent="saveClient">
                  <label class="os-field">
                    <span class="os-label">{{ $t("onlineSyncCloudUrl") }}</span>
                    <input
                      v-model.trim="clientForm.cloudBaseUrl"
                      type="url"
                      dir="ltr"
                      class="os-input"
                      placeholder="https://api.example.com"
                      autocomplete="off"
                      required
                    />
                    <small class="os-help">{{ $t("onlineSyncCloudUrlHint") }}</small>
                  </label>

                  <label class="os-field">
                    <span class="os-label">{{ $t("onlineSyncKey") }}</span>
                    <input
                      v-model.trim="clientForm.syncKey"
                      type="password"
                      dir="ltr"
                      class="os-input"
                      :placeholder="client.hasKey ? client.syncKeyMasked : 'lrs_...'"
                      autocomplete="new-password"
                    />
                    <small class="os-help">
                      {{ client.hasKey ? $t("onlineSyncKeyKeepHint") : $t("onlineSyncKeyHint") }}
                    </small>
                  </label>

                  <label class="os-toggle">
                    <input type="checkbox" v-model="clientForm.isEnabled" />
                    <span>{{ $t("onlineSyncEnableClient") }}</span>
                  </label>

                  <div class="os-actions">
                    <button type="submit" class="users-add-button" :disabled="savingClient">
                      <b-spinner small v-if="savingClient" class="me-2"></b-spinner>
                      <b-icon v-else icon="check2-circle" class="button-icon"></b-icon>
                      <span class="button-text">{{ $t("onlineSyncSaveAndConnect") }}</span>
                    </button>
                  </div>
                </form>

                <div v-if="client.remoteCommercialUserId" class="os-info-box">
                  <div>
                    <strong>{{ $t("onlineSyncLinkedRestaurant") }}:</strong>
                    {{ client.remoteRestaurantName || "—" }}
                  </div>
                  <div>
                    <strong>{{ $t("onlineSyncMenuPath") }}:</strong>
                    <code dir="ltr">{{ client.menuPath }}</code>
                    ·
                    <strong>{{ $t("onlineSyncOrderPath") }}:</strong>
                    <code dir="ltr">{{ client.orderPath }}</code>
                  </div>
                  <small class="os-help">{{ $t("onlineSyncPathHint") }}</small>
                </div>

                <div v-if="client.lastError" class="os-error-box">
                  <b-icon icon="exclamation-triangle-fill"></b-icon>
                  <div>
                    <div>{{ translateError(client.lastError) }}</div>
                    <small>{{ formatDate(client.lastErrorAt) }}</small>
                  </div>
                </div>

                <ul class="os-how">
                  <li>{{ $t("onlineSyncHowMenu") }}</li>
                  <li>{{ $t("onlineSyncHowOrders") }}</li>
                  <li>{{ $t("onlineSyncHowOffline") }}</li>
                </ul>
              </div>
            </div>
          </template>

          <!-- ============ Cloud: accept a local install ============ -->
          <div v-if="showServer" class="app-section-card os-card">
            <div class="app-section-header">
              <div class="app-section-title-wrap">
                <div class="app-section-icon-wrap">
                  <b-icon icon="cloud-check-fill"></b-icon>
                </div>
                <div>
                  <h3 class="app-section-title">{{ $t("onlineSyncServerTitle") }}</h3>
                  <p class="app-section-subtitle">{{ $t("onlineSyncServerHint") }}</p>
                </div>
              </div>
            </div>

            <div class="app-section-body">
              <div class="os-status-row">
                <span class="os-badge" :class="serverBadgeClass">{{ serverStatusLabel }}</span>
                <span v-if="link.exists" class="os-meta">
                  {{ $t("onlineSyncLastContact") }}: {{ formatDate(link.lastSeenAt) }}
                </span>
                <span v-if="link.exists" class="os-meta">
                  {{ $t("onlineSyncLastMenuPush") }}: {{ formatDate(link.lastMenuPushAt) }}
                </span>
                <span v-if="link.exists" class="os-meta">
                  {{ $t("onlineSyncPendingOrders") }}: {{ link.pendingOrders || 0 }}
                </span>
                <span v-if="link.clientMachine" class="os-meta" dir="ltr">
                  {{ link.clientMachine }}<template v-if="link.clientVersion"> · v{{ link.clientVersion }}</template>
                </span>
              </div>

              <div class="os-info-box">
                <div>
                  <strong>{{ $t("onlineSyncMenuPath") }}:</strong>
                  <code dir="ltr">/menu/{{ link.commercialUserId }}</code>
                  ·
                  <strong>{{ $t("onlineSyncOrderPath") }}:</strong>
                  <code dir="ltr">/order/{{ link.commercialUserId }}</code>
                </div>
              </div>

              <div v-if="generatedKey" class="os-key-box">
                <div class="os-key-title">
                  <b-icon icon="key-fill"></b-icon>
                  {{ $t("onlineSyncNewKey") }}
                </div>
                <div class="os-key-row">
                  <code dir="ltr" class="os-key">{{ generatedKey }}</code>
                  <button type="button" class="btn-refresh" @click="copyKey">
                    <b-icon icon="clipboard" class="button-icon"></b-icon>
                    <span class="button-text">{{ $t("copy") || "نسخ" }}</span>
                  </button>
                </div>
                <small class="os-warning-text">{{ $t("onlineSyncKeyShownOnce") }}</small>
              </div>

              <p v-if="link.isEnabled" class="os-warning-text">{{ $t("onlineSyncMenuOwnedWarning") }}</p>

              <div class="os-actions">
                <button type="button" class="users-add-button" @click="generateKey" :disabled="generatingKey">
                  <b-spinner small v-if="generatingKey" class="me-2"></b-spinner>
                  <b-icon v-else icon="key-fill" class="button-icon"></b-icon>
                  <span class="button-text">
                    {{ link.exists ? $t("onlineSyncRegenerateKey") : $t("onlineSyncGenerateKey") }}
                  </span>
                </button>
                <button
                  v-if="link.exists"
                  type="button"
                  class="btn-refresh"
                  @click="toggleLink"
                  :disabled="updatingLink"
                >
                  <b-spinner small v-if="updatingLink" class="me-1"></b-spinner>
                  <b-icon v-else :icon="link.isEnabled ? 'pause-circle' : 'play-circle'" class="button-icon"></b-icon>
                  <span class="button-text">
                    {{ link.isEnabled ? $t("onlineSyncDisableLink") : $t("onlineSyncEnableLink") }}
                  </span>
                </button>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<script>
import AppHeader from "@/components/Layout/AppHeader.vue";
import { HTTP } from "@/http/api.js";

const POLL_MS = 10000;

/** Error codes the backend stores or returns (see OnlineSyncErrors). */
const KNOWN_ERROR_CODES = [
  "onlineSyncServerDisabled",
  "onlineSyncInvalidKey",
  "onlineSyncLinkDisabled",
  "onlineSyncInvalidImage",
  "onlineSyncImageHashMismatch",
  "onlineSyncClientDisabled",
  "onlineSyncInvalidCloudUrl",
  "onlineSyncMissingKey",
  "onlineSyncInProgress",
  "onlineSyncTimeout",
  "onlineSyncNetworkError",
  "imageUploadFailed",
  "requestTooLarge",
  "invalidServerResponse",
];

export default {
  name: "OnlineSyncView",
  components: { AppHeader },
  data() {
    return {
      loading: false,
      loaded: false,
      syncing: false,
      savingClient: false,
      generatingKey: false,
      updatingLink: false,
      generatedKey: "",
      client: {
        clientFeatureEnabled: false,
        configured: false,
        cloudBaseUrl: "",
        hasKey: false,
        syncKeyMasked: "",
        isEnabled: false,
        isConnected: false,
        isSyncInProgress: false,
        remoteCommercialUserId: null,
        remoteRestaurantName: null,
        menuPath: null,
        orderPath: null,
        lastConnectedAt: null,
        lastMenuPushAt: null,
        lastOrdersPullAt: null,
        ordersImportedCount: 0,
        lastError: null,
        lastErrorAt: null,
      },
      clientForm: {
        cloudBaseUrl: "",
        syncKey: "",
        isEnabled: true,
      },
      clientFormDirty: false,
      link: {
        serverFeatureEnabled: false,
        commercialUserId: null,
        exists: false,
        isEnabled: false,
        keyPrefix: null,
        lastSeenAt: null,
        isOnline: false,
        lastMenuPushAt: null,
        clientMachine: null,
        clientVersion: null,
        pendingOrders: 0,
      },
      pollTimer: null,
    };
  },
  computed: {
    showClient() {
      return !!this.client.clientFeatureEnabled;
    },
    showServer() {
      return !!this.link.serverFeatureEnabled;
    },
    clientConnectionLabel() {
      if (!this.client.configured || !this.client.isEnabled) return this.$t("onlineSyncNotConfigured");
      return this.client.isConnected ? this.$t("connected") : this.$t("disconnected");
    },
    clientConnectionTone() {
      if (!this.client.configured || !this.client.isEnabled) return "app-overview-stat-icon--info";
      return this.client.isConnected ? "app-overview-stat-icon--success" : "app-overview-stat-icon--warning";
    },
    serverStatusLabel() {
      if (!this.link.exists) return this.$t("onlineSyncNotLinked");
      if (!this.link.isEnabled) return this.$t("onlineSyncLinkPaused");
      return this.link.isOnline ? this.$t("onlineSyncRestaurantOnline") : this.$t("onlineSyncRestaurantOffline");
    },
    serverBadgeClass() {
      if (!this.link.exists || !this.link.isEnabled) return "os-badge--muted";
      return this.link.isOnline ? "os-badge--ok" : "os-badge--bad";
    },
  },
  watch: {
    clientForm: {
      deep: true,
      handler() {
        this.clientFormDirty = true;
      },
    },
  },
  mounted() {
    this.loadAll();
    this.pollTimer = setInterval(() => this.loadAll(true), POLL_MS);
  },
  beforeDestroy() {
    if (this.pollTimer) clearInterval(this.pollTimer);
  },
  methods: {
    formatDate(value) {
      if (!value) return "—";
      try {
        return new Date(value).toLocaleString(this.$i18n?.locale === "en" ? "en" : "ar-IQ");
      } catch (e) {
        return String(value);
      }
    },
    translateError(message) {
      if (!message) return "";
      return String(message)
        .split(" | ")
        .map((part) => {
          const sep = part.indexOf(":");
          const code = (sep > 0 ? part.slice(0, sep) : part).trim();
          const detail = sep > 0 ? part.slice(sep + 1).trim() : "";
          if (KNOWN_ERROR_CODES.includes(code) && this.$te(code)) {
            return detail ? `${this.$t(code)} (${detail})` : this.$t(code);
          }
          if (code === "itemNotFound") {
            return `${this.$t("onlineSyncItemNotFound")}: ${detail}`;
          }
          return part;
        })
        .join(" — ");
    },
    apiError(error, fallbackKey) {
      const status = error?.response?.status;
      if (status === 401 || status === 403) return;
      const msg = error?.response?.data?.message;
      this.$toast.error(msg ? this.translateError(msg) : this.$t(fallbackKey), { timeout: 5000 });
    },
    async loadAll(silent = false) {
      if (!silent) this.loading = true;
      try {
        await Promise.allSettled([this.loadClient(), this.loadLink()]);
      } finally {
        this.loaded = true;
        if (!silent) this.loading = false;
      }
    },
    async loadClient() {
      try {
        const res = await HTTP.get("OnlineSync/client");
        const data = res?.data?.data || {};
        this.client = { ...this.client, ...data };
        if (!this.clientFormDirty) {
          this.clientForm = {
            cloudBaseUrl: data.cloudBaseUrl || "",
            syncKey: "",
            isEnabled: data.configured ? !!data.isEnabled : true,
          };
          this.$nextTick(() => {
            this.clientFormDirty = false;
          });
        }
      } catch (error) {
        this.client.clientFeatureEnabled = false;
      }
    },
    async loadLink() {
      try {
        const res = await HTTP.get("OnlineSync/link");
        this.link = { ...this.link, ...(res?.data?.data || {}) };
      } catch (error) {
        this.link.serverFeatureEnabled = false;
      }
    },
    async saveClient() {
      if (this.savingClient) return;
      this.savingClient = true;
      try {
        await HTTP.put("OnlineSync/client", {
          cloudBaseUrl: this.clientForm.cloudBaseUrl,
          syncKey: this.clientForm.syncKey || null,
          isEnabled: this.clientForm.isEnabled,
        });
        this.clientFormDirty = false;
        this.clientForm.syncKey = "";
        this.$toast.success(this.$t("settingsSaved"));
        await this.loadClient();
        if (this.clientForm.isEnabled) {
          await this.syncNow();
        }
      } catch (error) {
        this.apiError(error, "saveFailed");
      } finally {
        this.savingClient = false;
      }
    },
    async syncNow() {
      if (this.syncing) return;
      this.syncing = true;
      try {
        const res = await HTTP.post("OnlineSync/client/sync-now", null, { timeout: 180000 });
        const data = res?.data?.data || {};
        if (res?.data?.errorStatus) {
          this.$toast.error(this.translateError(res?.data?.message) || this.$t("onlineSyncFailed"), { timeout: 6000 });
        } else {
          this.$toast.success(
            this.$t("onlineSyncDone", {
              orders: data.ordersImported || 0,
              images: data.imagesUploaded || 0,
            })
          );
        }
      } catch (error) {
        this.apiError(error, "onlineSyncFailed");
      } finally {
        this.syncing = false;
        await this.loadClient();
      }
    },
    async generateKey() {
      if (this.link.exists) {
        const ok = await this.$confirm({ message: this.$t("onlineSyncRegenerateConfirm") });
        if (!ok) return;
      } else {
        const ok = await this.$confirm({ message: this.$t("onlineSyncMenuOwnedWarning") });
        if (!ok) return;
      }
      this.generatingKey = true;
      try {
        const res = await HTTP.post("OnlineSync/link/generate-key");
        const data = res?.data?.data || {};
        this.generatedKey = data.syncKey || "";
        if (data.link) this.link = { ...this.link, ...data.link };
      } catch (error) {
        this.apiError(error, "saveFailed");
      } finally {
        this.generatingKey = false;
      }
    },
    async toggleLink() {
      const enable = !this.link.isEnabled;
      if (!enable) {
        const ok = await this.$confirm({ message: this.$t("onlineSyncDisableConfirm") });
        if (!ok) return;
      }
      this.updatingLink = true;
      try {
        const res = await HTTP.put("OnlineSync/link", { isEnabled: enable });
        this.link = { ...this.link, ...(res?.data?.data || {}) };
      } catch (error) {
        this.apiError(error, "saveFailed");
      } finally {
        this.updatingLink = false;
      }
    },
    async copyKey() {
      const text = this.generatedKey;
      if (!text) return;
      try {
        if (navigator.clipboard && window.isSecureContext) {
          await navigator.clipboard.writeText(text);
        } else {
          const area = document.createElement("textarea");
          area.value = text;
          area.setAttribute("readonly", "");
          area.style.position = "fixed";
          area.style.opacity = "0";
          document.body.appendChild(area);
          area.select();
          document.execCommand("copy");
          document.body.removeChild(area);
        }
        this.$toast.success(this.$t("onlineSyncKeyCopied"));
      } catch (e) {
        this.$toast.error(this.$t("onlineSyncCopyFailed"));
      }
    },
  },
};
</script>

<style scoped>
.os-card {
  margin-bottom: 1rem;
}

.os-empty {
  display: flex;
  align-items: center;
  gap: 0.6rem;
  color: var(--text-secondary);
}

.os-form {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(260px, 1fr));
  gap: 1rem 1.25rem;
  align-items: start;
}

.os-field {
  display: flex;
  flex-direction: column;
  gap: 0.35rem;
  margin: 0;
}

.os-label {
  font-weight: 600;
  font-size: 0.9rem;
}

.os-input {
  width: 100%;
  padding: 0.55rem 0.75rem;
  border-radius: 0.5rem;
  border: 1px solid var(--border-color);
  background: var(--bg-primary);
  color: var(--text-primary);
  font-size: 0.92rem;
}

.os-input:focus {
  outline: none;
  border-color: var(--primary-color);
  box-shadow: 0 0 0 3px color-mix(in srgb, var(--primary-color) 15%, transparent);
}

.os-help {
  color: var(--text-secondary);
  font-size: 0.8rem;
}

.os-toggle {
  display: inline-flex;
  align-items: center;
  gap: 0.5rem;
  font-weight: 600;
  cursor: pointer;
  align-self: center;
  margin: 0;
}

.os-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 0.75rem;
  grid-column: 1 / -1;
  margin-top: 0.25rem;
}

.os-info-box {
  margin-top: 1rem;
  padding: 0.75rem 1rem;
  border-radius: 0.6rem;
  background: color-mix(in srgb, var(--primary-color) 6%, transparent);
  border: 1px solid color-mix(in srgb, var(--primary-color) 18%, transparent);
  display: flex;
  flex-direction: column;
  gap: 0.35rem;
  font-size: 0.9rem;
}

.os-info-box code,
.os-key {
  font-family: Consolas, "Courier New", monospace;
  font-size: 0.88rem;
  word-break: break-all;
}

.os-error-box {
  margin-top: 1rem;
  padding: 0.75rem 1rem;
  border-radius: 0.6rem;
  background: rgba(239, 68, 68, 0.08);
  border: 1px solid rgba(239, 68, 68, 0.3);
  color: var(--danger-color, #dc2626);
  display: flex;
  gap: 0.6rem;
  align-items: flex-start;
  font-size: 0.88rem;
  word-break: break-word;
}

.os-how {
  margin: 1rem 0 0;
  padding-inline-start: 1.2rem;
  color: var(--text-secondary);
  font-size: 0.86rem;
  line-height: 1.8;
}

.os-status-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.6rem 1.2rem;
}

.os-meta {
  color: var(--text-secondary);
  font-size: 0.86rem;
}

.os-badge {
  display: inline-block;
  padding: 0.25rem 0.7rem;
  border-radius: 999px;
  font-size: 0.8rem;
  font-weight: 700;
}

.os-badge--ok {
  background: rgba(34, 197, 94, 0.15);
  color: #16a34a;
}

.os-badge--bad {
  background: rgba(239, 68, 68, 0.15);
  color: #dc2626;
}

.os-badge--muted {
  background: rgba(100, 116, 139, 0.15);
  color: #475569;
}

.os-key-box {
  margin-top: 1rem;
  padding: 0.85rem 1rem;
  border-radius: 0.6rem;
  border: 1px dashed var(--primary-color);
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
}

.os-key-title {
  font-weight: 700;
  display: flex;
  align-items: center;
  gap: 0.4rem;
}

.os-key-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.75rem;
}

.os-warning-text {
  margin: 0.75rem 0 0;
  color: #b45309;
  font-size: 0.86rem;
}

.online-sync-page .os-actions {
  margin-top: 1rem;
}
</style>
