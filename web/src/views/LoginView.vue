<script setup lang="ts">
import axios from 'axios';
import { reactive, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { useAuthStore } from '@/stores/auth';
import { extractFieldErrors, extractMessage } from '@/api/http';

const auth = useAuthStore();
const router = useRouter();
const route = useRoute();

const form = reactive({ userName: '', password: '', remember: true });
const fieldErrors = ref<Record<string, string[]>>({});
const formError = ref('');
const loading = ref(false);

async function submit(): Promise<void> {
  // 提交前清掉上一次的错误，否则用户改了字段还看到红字，会以为没生效
  fieldErrors.value = {};
  formError.value = '';
  loading.value = true;

  try {
    await auth.login(form.userName, form.password, form.remember);
  } catch (error) {
    // 没有 response 说明请求根本没到后端（后端没启动/端口不对），
    // 不能和"密码错误"混成一句话，否则会让人一直怀疑密码。
    if (axios.isAxiosError(error) && !error.response) {
      formError.value = '无法连接后端服务，请确认后端已在 5199 端口启动。';
      return;
    }

    // 字段级错误就地显示；整体错误才放顶部
    fieldErrors.value = extractFieldErrors(error);
    formError.value = extractMessage(error, '登录失败，请检查用户名与密码');
    return;
  } finally {
    loading.value = false;
  }

  // 登录成功后再跳转。跳转失败不能被说成“登录失败”，
  // 否则用户会以为密码错了，实际是路由/权限落点的问题。
  try {
    const redirect = (route.query.redirect as string) || '/';
    await router.replace(redirect);
  } catch {
    formError.value = '登录成功，但页面跳转失败，请刷新后重试。';
  }
}
</script>

<template>
  <div class="login">
    <div class="login__panel">
      <h1 class="login__title">WMS 仓储管理系统</h1>
      <p class="login__hint">请使用登录账号，不是员工工号</p>

      <el-alert v-if="formError" :title="formError" type="error" show-icon :closable="false" class="login__alert" />

      <el-form label-position="top" @submit.prevent="submit">
        <el-form-item label="用户名">
          <el-input v-model="form.userName" autocomplete="username" placeholder="请输入登录账号" />
          <div v-for="msg in fieldErrors.userName ?? fieldErrors.UserName ?? []" :key="msg" class="login__field-error">
            {{ msg }}
          </div>
        </el-form-item>

        <el-form-item label="密码">
          <el-input
            v-model="form.password"
            type="password"
            show-password
            autocomplete="current-password"
            placeholder="请输入密码"
            @keyup.enter="submit"
          />
          <div v-for="msg in fieldErrors.password ?? fieldErrors.Password ?? []" :key="msg" class="login__field-error">
            {{ msg }}
          </div>
        </el-form-item>

        <el-form-item>
          <el-checkbox v-model="form.remember">记住我</el-checkbox>
        </el-form-item>

        <el-button type="primary" class="login__submit" :loading="loading" @click="submit">登录</el-button>
      </el-form>
    </div>
  </div>
</template>

<style scoped>
.login {
  height: 100%;
  display: flex;
  align-items: center;
  justify-content: center;
  background: var(--wms-bg-page);
}

.login__panel {
  width: 360px;
  background: var(--wms-bg-surface);
  border-radius: var(--wms-radius-md);
  box-shadow: var(--wms-shadow);
  padding: var(--wms-space-6);
}

.login__title {
  margin: 0 0 var(--wms-space-1);
  font-size: 18px;
  line-height: 26px;
  font-weight: 600;
}

.login__hint {
  margin: 0 0 var(--wms-space-4);
  color: var(--wms-text-muted);
  font-size: 12px;
}

.login__alert {
  margin-bottom: var(--wms-space-3);
}

.login__field-error {
  color: var(--wms-danger);
  font-size: 12px;
  line-height: 20px;
  margin-top: var(--wms-space-1);
}

.login__submit {
  width: 100%;
  height: 40px;
}
</style>
