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
  timeout: 30_000,
  expect: { timeout: 8_000 },
  fullyParallel: false,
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
