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

/**
 * 权限不足时的落点：按菜单优先级找第一个当前账号能进的页面。
 * 不能固定回 /master-data/materials —— 拣货员没有 masterdata.view 时，
 * 那个页面又会把他踢回来，形成无限重定向。
 */
function firstAccessiblePath(auth: ReturnType<typeof useAuthStore>): string | null {
  const candidates = [
    { path: '/outbound/pick-tasks', permission: 'outbound.pick.claim' },
    { path: '/inventory/stocktake', permission: 'inventory.view' },
    { path: '/reports/inventory', permission: 'inventory.view' },
    { path: '/inbound/receipts', permission: 'inbound.view' },
    { path: '/master-data/materials', permission: 'masterdata.view' }
  ];

  return candidates.find((item) => auth.has(item.permission))?.path ?? null;
}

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
    const fallback = firstAccessiblePath(auth);

    // 找不到任何可访问页面时停在登录页，避免继续重定向；
    // 正常账号至少会命中一个菜单，不会走到这里。
    return fallback ? { path: fallback } : { path: '/login' };
  }

  return true;
});

export default router;
