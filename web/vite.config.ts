import { defineConfig } from 'vite';
import vue from '@vitejs/plugin-vue';
import { fileURLToPath, URL } from 'node:url';

// 开发期把 /api 代理到后端，避免前端代码里出现硬编码域名。
// 生产由反向代理（Nginx）承担同样职责，前端构建产物只认相对路径 /api。
export default defineConfig({
  plugins: [vue()],
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url))
    }
  },
  server: {
    port: 5173,
    proxy: {
      '/api': {
        target: 'http://127.0.0.1:5199',
        changeOrigin: true
      }
    }
  }
});
