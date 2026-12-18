import { test, expect } from '@playwright/test';

/**
 * U1 冒烟：登录 → 主数据列表 → 权限守卫。
 *
 * 这些断言针对的是"浏览器里真实发生的事"，而 HTTP 层测试证明不了：
 * - 未登录访问受保护路由会被重定向到 /login
 * - 登录后真的跳到了物料列表，而且表格里有数据行
 * - 侧边栏按权限点渲染出菜单
 * - 清掉 token 再访问，又会被踢回登录页
 */

const USER = 'admin';
const PASSWORD = 'Admin@12345';

test('未登录访问受保护页面会被重定向到登录页', async ({ page }) => {
  // 显式清掉本地 token：不依赖"新上下文一定干净"这个隐含假设，
  // 否则一旦复用了带登录态的环境，这条用例会假失败（曾真实发生过）
  await page.goto('/login');
  await page.evaluate(() => localStorage.clear());

  await page.goto('/master-data/materials');

  await expect(page).toHaveURL(/\/login/);
  await expect(page.getByRole('heading', { name: 'WMS 仓储管理系统' })).toBeVisible();
});

test('登录成功后进入物料列表并渲染表格数据', async ({ page }) => {
  await page.goto('/login');

  await page.getByPlaceholder('请输入登录账号').fill(USER);
  await page.getByPlaceholder('请输入密码').fill(PASSWORD);
  await page.getByRole('button', { name: '登录' }).click();

  // 路由守卫会把 redirect 带回首页
  await expect(page).toHaveURL(/\/master-data\/materials/);

  // 表格存在且有真实数据行（种子数据 + 联调数据）
  const rows = page.locator('.el-table__body-wrapper tbody tr');
  await expect(rows.first()).toBeVisible();
  expect(await rows.count()).toBeGreaterThan(0);

  // 侧边栏菜单按权限点渲染
  await expect(page.getByRole('menuitem', { name: '物料' })).toBeVisible();

  // 数字/状态列的基本规范：状态用标签而不是纯文本
  // 必须限定在表体里：Element Plus 会在 .hidden-columns 里复制一份单元格内容用于测宽，
  // 那部分 visibility: hidden，不限定范围会命中的是这份量宽用的影子节点。
  await expect(page.locator('.el-table__body .el-tag').first()).toBeVisible();
});

test('刷新页面后仍保持登录（token 在 localStorage，权限点通过 /auth/me 补回）', async ({ page }) => {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill(USER);
  await page.getByPlaceholder('请输入密码').fill(PASSWORD);
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);

  await page.reload();

  await expect(page).toHaveURL(/\/master-data\/materials/);
  await expect(page.locator('.el-table__body-wrapper tbody tr').first()).toBeVisible();
});

test('清掉 token 后访问受保护页面会被踢回登录页', async ({ page }) => {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill(USER);
  await page.getByPlaceholder('请输入密码').fill(PASSWORD);
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);

  await page.evaluate(() => localStorage.removeItem('wms.token'));
  await page.goto('/master-data/materials');

  await expect(page).toHaveURL(/\/login/);
});

test('不勾记住我时 token 只存 sessionStorage，关掉标签页后失效', async ({ page, context }) => {
  await page.goto('/login');
  await page.getByPlaceholder('请输入登录账号').fill(USER);
  await page.getByPlaceholder('请输入密码').fill(PASSWORD);
  // Element Plus 的真实 input 是隐藏的，点可见 label 才会触发 v-model
  await page.locator('.el-checkbox').filter({ hasText: '记住我' }).click();
  await page.getByRole('button', { name: '登录' }).click();
  await expect(page).toHaveURL(/\/master-data\/materials/);

  const stored = await page.evaluate(() => ({
    local: localStorage.getItem('wms.token'),
    session: sessionStorage.getItem('wms.token')
  }));
  expect(stored.local).toBeNull();
  expect(stored.session).toBeTruthy();

  // sessionStorage 是“每个标签页各一份”：新标签页不会继承原标签页的登录态。
  const anotherTab = await context.newPage();
  await anotherTab.goto('/master-data/materials');
  await expect(anotherTab).toHaveURL(/\/login/);
  await anotherTab.close();
});
