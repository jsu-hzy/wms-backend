import { defineConfig, devices } from '@playwright/test';

/**
 * E2E 配置。
 *
 * 两个关键决定：
 * 1. 浏览器二进制不装 C 盘：由 tools/run-e2e.ps1 设置 PLAYWRIGHT_BROWSERS_PATH，
 *    这里只依赖环境变量，不在配置里写死路径（避免换机器就失效）。
 * 2. webServer 自动拉起前端与后端，测试不依赖"先手动起服务"，
 *    否则 CI 上必然出现"忘了起后端 → 全红"。
 */
export default defineConfig({
  testDir: './tests/e2e',

  // 产物写到系统临时目录，不落在仓库里。
  // 原因：失败用例会留下截图/trace，仓库内累积上千文件后，
  // Playwright 启动前的自清理会被环境的批量删除保护拦下，整个测试跑不起来。
  // 放到临时目录既避免污染仓库，也避免触发那个保护。
  outputDir: process.env.TEMP ? `${process.env.TEMP}/wms-e2e-output` : './test-results',
  // 这套用例会同时拉前后端 + 浏览器，本机资源紧张时 30s 会假失败。
  // 调大超时是"承认环境慢"，而不是靠 retry 掩盖问题 —— retry 会让真 bug 变成偶发。
  timeout: 60_000,
  expect: { timeout: 15_000 },
  fullyParallel: false,

  // 必须串行：拣货用例会扣库存、入库用例会加库存，而两者都用
  // "/api/reports/inventory-onhand 的总量" 作为断言基准。
  // 多 worker 并行时它们互相改数，断言就会看到"凭空多 4 / 少 5"——
  // 这不是被测代码错，是测试之间共享了可变状态。
  workers: 1,

  retries: 0,
  reporter: [['list'], ['html', { open: 'never' }]],

  use: {
    baseURL: 'http://127.0.0.1:5173',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    locale: 'zh-CN'
  },

  projects: [
    { name: 'chromium', use: { ...devices['Desktop Chrome'] } }
  ],

  webServer: [
    {
      // 后端：等 /health 可访问再跑测试
      command: '"D:/01-DevEnv/dotnet10/dotnet.exe" run --project ../src/Wms.Api --no-build --urls http://127.0.0.1:5199',
      url: 'http://127.0.0.1:5199/health',
      reuseExistingServer: true,
      timeout: 120_000,
      stdout: 'ignore',
      stderr: 'pipe'
    },
    {
      // 前端：显式绑定 127.0.0.1，否则 Windows 上可能只监听 ::1
      command: 'npm run dev -- --port 5173 --host 127.0.0.1',
      url: 'http://127.0.0.1:5173',
      reuseExistingServer: true,
      timeout: 120_000,
      stdout: 'ignore',
      stderr: 'pipe'
    }
  ]
});
