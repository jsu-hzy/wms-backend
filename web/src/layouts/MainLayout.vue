<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { useAuthStore } from '@/stores/auth';

const auth = useAuthStore();
const route = useRoute();
const router = useRouter();

// 菜单按权限点过滤：没有 masterdata.view 的人看不到这一组
const menus = computed(() => {
  const items = [
    { path: '/master-data/materials', title: '物料', permission: 'masterdata.view' },
    { path: '/master-data/warehouses', title: '仓库库区', permission: 'masterdata.view' },
    { path: '/master-data/partners', title: '往来单位', permission: 'masterdata.view' },
    { path: '/master-data/employees', title: '员工', permission: 'masterdata.view' },
    { path: '/inbound/receipts', title: '收货单', permission: 'inbound.view' },
    { path: '/outbound/requisitions', title: '要料单', permission: 'outbound.pick.claim' },
    { path: '/outbound/pick-tasks', title: '拣货任务', permission: 'outbound.pick.claim' },
    { path: '/inventory/stocktake', title: '盘点计划', permission: 'inventory.view' },
    { path: '/reports/inventory', title: '库存看板', permission: 'inventory.view' }
  ];

  return items.filter((item) => auth.has(item.permission));
});

const activePath = computed(() => route.path);

function handleLogout(): void {
  auth.logout();
  router.push('/login');
}
</script>

<template>
  <el-container class="layout">
    <el-aside width="200px" class="layout__aside">
      <div class="layout__brand">WMS</div>

      <el-menu :default-active="activePath" router class="layout__menu">
        <el-menu-item v-for="menu in menus" :key="menu.path" :index="menu.path">
          {{ menu.title }}
        </el-menu-item>
      </el-menu>
    </el-aside>

    <el-container>
      <el-header class="layout__header">
        <span class="layout__current">{{ route.meta.title ?? '' }}</span>

        <div class="layout__user">
          <span>{{ auth.displayName || auth.userName }}</span>
          <el-button link type="primary" @click="handleLogout">退出</el-button>
        </div>
      </el-header>

      <el-main class="layout__main">
        <router-view />
      </el-main>
    </el-container>
  </el-container>
</template>

<style scoped>
.layout {
  height: 100%;
}

.layout__aside {
  background: var(--wms-bg-surface);
  border-right: 1px solid var(--wms-border-light);
  display: flex;
  flex-direction: column;
}

.layout__brand {
  height: 56px;
  display: flex;
  align-items: center;
  padding: 0 var(--wms-space-4);
  font-size: 16px;
  font-weight: 600;
  letter-spacing: 1px;
  border-bottom: 1px solid var(--wms-border-light);
}

.layout__menu {
  border-right: none;
  flex: 1;
}

.layout__header {
  height: 56px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  background: var(--wms-bg-surface);
  border-bottom: 1px solid var(--wms-border-light);
  padding: 0 var(--wms-space-4);
}

.layout__current {
  color: var(--wms-text-regular);
}

.layout__user {
  display: flex;
  align-items: center;
  gap: var(--wms-space-3);
  color: var(--wms-text-regular);
}

.layout__main {
  padding: 0;
  background: var(--wms-bg-page);
}
</style>
