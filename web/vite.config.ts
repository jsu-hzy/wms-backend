import { defineConfig } from 'vite';
import vue from '@vitejs/plugin-vue';
import AutoImport from 'unplugin-auto-import/vite';
import Components from 'unplugin-vue-components/vite';
import { ElementPlusResolver } from 'unplugin-vue-components/resolvers';
import ElementPlus from 'unplugin-element-plus/vite';
import { fileURLToPath, URL } from 'node:url';

// 开发期把 /api 代理到后端，避免前端代码里出现硬编码域名。
// 生产由反向代理（Nginx）承担同样职责，前端构建产物只认相对路径 /api。
export default defineConfig({
  plugins: [
    vue(),

    // 按需引入 Element Plus：
    // 全量引入时主 chunk 1.1 MB，首屏要等全套组件和样式下载完。
    // 这两个插件把「模板里用到的组件」和「API 用到的 message/message-box」按需编译。
    AutoImport({ resolvers: [ElementPlusResolver()] }),
    Components({ resolvers: [ElementPlusResolver()] }),

    // 处理 ElMessage / ElMessageBox 这类以函数方式调用的组件样式，
    // 不加它会出现"弹窗没样式"的经典问题
    ElementPlus({})
  ],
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
