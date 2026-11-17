import http from './http';
import type { LoginResponse, CurrentUserResponse } from './types';

export async function login(userName: string, password: string): Promise<LoginResponse> {
  const { data } = await http.post<LoginResponse>('/auth/login', { userName, password });
  return data;
}

export async function fetchCurrentUser(): Promise<CurrentUserResponse> {
  const { data } = await http.get<CurrentUserResponse>('/auth/me');
  return data;
}
