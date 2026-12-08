import axios from 'axios';

// Base URL of the ASP.NET Core API (no trailing slash), e.g. https://localhost:5001. Set in client/.env.local.
export const API_BASE_URL = (import.meta.env.VITE_API_URL ?? 'https://localhost:5001').replace(/\/+$/, '');

export const api = axios.create({
    baseURL: `${API_BASE_URL}/api`,
});

api.interceptors.request.use((config) => {
    const token = localStorage.getItem('token');
    if (token) {
        config.headers.Authorization = `Bearer ${token}`;
    }
    return config;
});
