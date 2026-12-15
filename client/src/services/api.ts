import axios from 'axios';

// Same origin as the page (see vite.config.ts). The session cookie is HttpOnly: the browser sends it by itself and
// no script, including this one, can read it.
export const api = axios.create({ baseURL: '/api' });
