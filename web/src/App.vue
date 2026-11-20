<script setup lang="ts">
// 本地化在按需引入下不能再用 app.use(ElementPlus, { locale })，
// 那会把整包拉回来；改为用 ConfigProvider 包裹（组件本身也是按需引入的）。
import zhCn from 'element-plus/es/locale/lang/zh-cn';
</script>

<template>
  <el-config-provider :locale="zhCn">
    <router-view />
  </el-config-provider>
</template>
