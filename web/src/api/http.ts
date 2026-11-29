import axios from 'axios';

/**
 * 全局 HTTP 客户端。
 *
 * 三个约定（对应 docs/ui/DESIGN.md §5）：
 * 1. token 只在这里挂载，页面里不出现 Authorization；
 * 2. 401 一律清 token 并跳登录页 —— 这是唯一该"踢出去"的状态；
 * 3. 422 不在拦截器里弹提示：它带字段级 errors，必须由页面就地显示在输入框下方，
 *    在这里统一弹 toast 会让用户不知道哪个字段错了。
 */
const http = axios.create({
  baseURL: '/api',
  timeout: 15000
});

export const TOKEN_KEY = 'wms.token';

/** 读 token：优先长期存储，没有再读当前标签页的临时存储。 */
export function readToken(): string {
  return localStorage.getItem(TOKEN_KEY) ?? sessionStorage.getItem(TOKEN_KEY) ?? '';
}

/** 保存 token：先清两边，再按“记住我”只写其中一边，避免旧 token 残留。 */
export function saveToken(token: string, remember: boolean): void {
  localStorage.removeItem(TOKEN_KEY);
  sessionStorage.removeItem(TOKEN_KEY);
  (remember ? localStorage : sessionStorage).setItem(TOKEN_KEY, token);
}

/** 退出/401：两边都清，防止“以为退出了其实另一个存储里还有”。 */
export function clearToken(): void {
  localStorage.removeItem(TOKEN_KEY);
  sessionStorage.removeItem(TOKEN_KEY);
}

http.interceptors.request.use((config) => {
  const token = readToken();
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }
  return config;
});

http.interceptors.response.use(
  (response) => response,
  (error) => {
    const status = error.response?.status;

    if (status === 401) {
      clearToken();
      // 用 location 而不是 router：拦截器里 import router 会形成循环依赖
      if (window.location.pathname !== '/login') {
        window.location.href = '/login';
      }
    }

    return Promise.reject(error);
  }
);

/** 把后端 422 的字段级错误取出来，页面用它做就地提示 */
export interface FieldErrors {
  [field: string]: string[];
}

export function extractFieldErrors(error: unknown): FieldErrors {
  const payload = (error as { response?: { data?: { errors?: FieldErrors } } })?.response?.data;
  return payload?.errors ?? {};
}

/** 取后端返回的可读错误文案（422 的 detail / 500 的 traceId） */
export function extractMessage(error: unknown, fallback = '操作失败，请稍后重试'): string {
  const data = (error as { response?: { data?: { detail?: string; title?: string } } })?.response?.data;
  return data?.detail ?? data?.title ?? fallback;
}

export default http;
