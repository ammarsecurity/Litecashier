<template>
  <div id="app">
    <router-view />
    <SystemSectionsFab v-if="showSectionsFab" />
  </div>
</template>


<script>
import { syncNotifyLocale } from '@/plugins/notifyPlugin';
import SystemSectionsFab from '@/components/Layout/SystemSectionsFab.vue';
import pendingOrderAlertSound from '@/utils/pendingOrderAlertSound.js';
import { onAuthSessionChanged } from '@/utils/authSessionBus.js';

export default {
  name: 'App',
  components: { SystemSectionsFab },
  data() {
    return {
      sessionTick: 0,
      unbindAuthSession: null,
    };
  },
  computed: {
    showSectionsFab() {
      void this.sessionTick;
      const token = localStorage.getItem('token');
      if (!token) return false;
      const route = this.$route;
      // Before the first navigation resolves, $route is the empty START route
      // (no meta). Mounting the FAB then fires authenticated polling on public
      // pages such as /order/:id, so wait for a matched route.
      if (!route || !route.matched || route.matched.length === 0) return false;
      if (route.matched.some((r) => r.meta && r.meta.requiresAuth === false)) return false;
      if (route.path === '/login' || route.path === '/register' || route.path === '/logout') return false;
      return true;
    },
  },
  watch: {
    '$i18n.locale'(locale) {
      syncNotifyLocale(locale);
    },
    '$route'() {
      this.bumpSession();
    },
  },
  mounted() {
    pendingOrderAlertSound.unlock();
    const savedTheme = localStorage.getItem('theme') || 'dark';
    const root = document.documentElement;
    root.classList.remove('light-theme', 'dark-theme');
    root.classList.add(`${savedTheme}-theme`);
    syncNotifyLocale(this.$i18n.locale);
    this.bumpSession();
    this.unbindAuthSession = onAuthSessionChanged(this.bumpSession);
  },
  beforeDestroy() {
    if (typeof this.unbindAuthSession === 'function') {
      this.unbindAuthSession();
      this.unbindAuthSession = null;
    }
  },
  methods: {
    bumpSession() {
      this.sessionTick += 1;
    },
  },
};
</script>
