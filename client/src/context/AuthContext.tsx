import { useState, useEffect, useCallback, type ReactNode } from "react";
import { api } from "../services/api";
import { AuthContext, type User } from "./auth";

const TOKEN_KEY = "token";
const USER_KEY = "user";

function clearStoredSession() {
    localStorage.removeItem(TOKEN_KEY);
    localStorage.removeItem(USER_KEY);
}

export function AuthProvider({ children }: { children: ReactNode }) {
    const [user, setUser] = useState<User | null>(null);
    const [loading, setLoading] = useState(true);

    const logout = useCallback(() => {
        clearStoredSession();
        setUser(null);
    }, []);

    const login = useCallback((token: string, userData: User) => {
        localStorage.setItem(TOKEN_KEY, token);
        localStorage.setItem(USER_KEY, JSON.stringify(userData));
        setUser(userData);
    }, []);

    useEffect(() => {
        const initAuth = async () => {
            const token = localStorage.getItem(TOKEN_KEY);
            const storedUser = localStorage.getItem(USER_KEY);

            if (token && storedUser) {
                setUser(JSON.parse(storedUser));
            }

            if (token) {
                try {
                    // Re-validate the stored token; an expired or revoked token clears the session.
                    const response = await api.get("/account/me");
                    if (response.data.isSuccess) {
                        setUser(response.data.data);
                        localStorage.setItem(USER_KEY, JSON.stringify(response.data.data));
                    } else {
                        logout();
                    }
                } catch {
                    logout();
                }
            }
            setLoading(false);
        };

        initAuth();
    }, [logout]);

    return (
        <AuthContext.Provider value={{ user, loading, login, logout }}>
            {children}
        </AuthContext.Provider>
    );
}
