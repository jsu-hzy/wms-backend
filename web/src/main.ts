import { createApp } from 'vue';
import { createPinia } from 'pinia';

// 不再全量引入 element-plus 与它的整包 CSS：
// 组件由 unplugin-vue-components 按需编译，样式由 unplugin-element-plus 自动引入。
// 全量引入会让首屏 chunk 达到 1.1 MB。
import './styles/tokens.css';

import App from './App.vue';
import router from './router';

const app = createApp(App);

app.use(createPinia());
app.use(router);

app.mount('#app');
