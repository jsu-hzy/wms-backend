import { createApp } from 'vue';
import { createPinia } from 'pinia';
import ElementPlus from 'element-plus';
import zhCn from 'element-plus/es/locale/lang/zh-cn';
import 'element-plus/dist/index.css';

// 令牌必须在 Element Plus 样式之后引入，才能覆盖默认变量
import './styles/tokens.css';

import App from './App.vue';
import router from './router';

const app = createApp(App);

app.use(createPinia());
app.use(router);
// 语言包只影响组件内置文案（分页、空状态、日期），不影响业务文案
app.use(ElementPlus, { locale: zhCn });

app.mount('#app');
