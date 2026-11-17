import { defineStore } from 'pinia';
import { ref, computed } from 'vue';
import { login as loginApi, fetchCurrentUser } from '@/api/auth';
import { TOKEN_KEY } from '@/api/http';

/**
 * 登录态。
 *
 * 权限点存在前端只用于**菜单与按钮显隐**（体验），不是安全边界 ——
 * 后端对每个写操作都做了权限点校验，改前端改不出权限。
 */
export const useAuthStore = defineStore('auth', () => {
  const token = ref(localStorage.getItem(TOKEN_KEY) ?? '');
  const userName = ref('');
  const displayName = ref('');
  const permissions = ref<string[]>([]);

  const isLoggedIn = computed(() => Boolean(token.value));

  /** 是否具备某权限点 */
  function has(permission: string): boolean {
    return permissions.value.includes(permission);
  }

  async function login(account: string, password: string): Promise<void> {
    const result = await loginApi(account, password);
    token.value = result.token;
    localStorage.setItem(TOKEN_KEY, result.token);
    userName.value = result.userName;
    displayName.value = result.displayName;
    permissions.value = result.permissions;
  }

  /** 刷新页面后补回用户信息（token 在 localStorage，权限点不在） */
  async function loadProfile(): Promise<void> {
    const me = await fetchCurrentUser();
    userName.value = me.userName;
    displayName.value = me.displayName;
    permissions.value = me.permissions;
  }

  function logout(): void {
    token.value = '';
    userName.value = '';
    displayName.value = '';
    permissions.value = [];
    localStorage.removeItem(TOKEN_KEY);
  }

  return { token, userName, displayName, permissions, isLoggedIn, has, login, loadProfile, logout };
});
