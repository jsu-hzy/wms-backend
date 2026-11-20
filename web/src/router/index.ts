import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router';
import { useAuthStore } from '@/stores/auth';

/**
 * 路由表。
 *
 * meta.permission 只是"这页要不要显示在菜单里"的依据；
 * 真正的接口权限由后端判定 —— 直接把 URL 敲进去也调不出数据。
 */
const routes: RouteRecordRaw[] = [
  {
    path: '/login',
    name: 'login',
    component: () => import('@/views/LoginView.vue'),
    meta: { public: true, title: '登录' }
  },
  {
    path: '/',
    component: () => import('@/layouts/MainLayout.vue'),
    redirect: '/master-data/materials',
    children: [
      {
        path: 'master-data/materials',
        name: 'materials',
        component: () => import('@/views/masterdata/MaterialList.vue'),
        meta: { title: '物料主数据', permission: 'masterdata.view' }
      },
      {
        path: 'master-data/warehouses',
        name: 'warehouses',
        component: () => import('@/views/masterdata/WarehouseList.vue'),
        meta: { title: '仓库与库区', permission: 'masterdata.view' }
      },
      {
        path: 'master-data/partners',
        name: 'partners',
        component: () => import('@/views/masterdata/PartnerList.vue'),
        meta: { title: '往来单位', permission: 'masterdata.view' }
      },
      {
        path: 'master-data/employees',
        name: 'employees',
        component: () => import('@/views/masterdata/EmployeeList.vue'),
        meta: { title: '员工', permission: 'masterdata.view' }
      },
      {
        path: 'inbound/receipts',
        name: 'receipts',
        component: () => import('@/views/inbound/ReceiptList.vue'),
        meta: { title: '收货单', permission: 'inbound.view' }
      },
      {
        path: 'inbound/receipts/:id',
        name: 'receipt-detail',
        component: () => import('@/views/inbound/ReceiptDetail.vue'),
        meta: { title: '收货单详情', permission: 'inbound.view' }
      },
      {
        path: 'outbound/requisitions',
        name: 'requisitions',
        component: () => import('@/views/outbound/RequisitionList.vue'),
        meta: { title: '要料单', permission: 'outbound.pick.claim' }
      },
      {
        path: 'outbound/pick-tasks',
        name: 'pick-tasks',
        component: () => import('@/views/outbound/PickTaskList.vue'),
        meta: { title: '拣货任务', permission: 'outbound.pick.claim' }
      },
      {
        path: 'inventory/stocktake',
        name: 'stocktake-plans',
        component: () => import('@/views/inventory/StocktakePlanList.vue'),
        meta: { title: '盘点计划', permission: 'inventory.view' }
      },
      {
        path: 'inventory/stocktake/:id',
        name: 'stocktake-detail',
        component: () => import('@/views/inventory/StocktakePlanDetail.vue'),
        meta: { title: '盘点单', permission: 'inventory.view' }
      },
      {
        path: 'reports/inventory',
        name: 'inventory-dashboard',
        component: () => import('@/views/reports/InventoryDashboard.vue'),
        meta: { title: '库存看板', permission: 'inventory.view' }
      }
    ]
  },
  { path: '/:pathMatch(.*)*', redirect: '/' }
];

const router = createRouter({
  history: createWebHistory(),
  routes
});

router.beforeEach(async (to) => {
  const auth = useAuthStore();

  if (to.meta.public) {
    return true;
  }

  if (!auth.isLoggedIn) {
    return { path: '/login', query: { redirect: to.fullPath } };
  }

  // 刷新后权限点为空，需要补一次；失败就当作登录失效
  if (auth.permissions.length === 0) {
    try {
      await auth.loadProfile();
    } catch {
      auth.logout();
      return { path: '/login' };
    }
  }

  const required = to.meta.permission as string | undefined;
  if (required && !auth.has(required)) {
    return { path: '/master-data/materials' };
  }

  return true;
});

export default router;
