import { useState, useEffect, useCallback, type ReactNode } from "react";
import { isAxiosError } from "axios";
import { api } from "../services/api";
import { AuthContext, type User } from "./auth";

// Versions before cookie sessions kept the login token here. Don't leave it lying around.
localStorage.removeItem("token");
localStorage.removeItem("user");

export function AuthProvider({ children }: { children: ReactNode }) {
    const [user, setUser] = useState<User | null>(null);
    const [loading, setLoading] = useState(true);

    useEffect(() => {
        // The cookie can't be read from here, so ask the server who is signed in.
        api.get("/account/me")
            .then((response) => setUser(response.data.data))
            .catch(() => setUser(null))
            .finally(() => setLoading(false));
    }, []);

    const sessionEnded = useCallback(() => setUser(null), []);

    const logout = useCallback(async () => {
        try {
            await api.post("/account/logout");
        } catch (err) {
            if (!isAxiosError(err) || err.response?.status !== 401) throw err; // 401: already signed out
        }
        setUser(null);
    }, []);

    return (
        <AuthContext.Provider value={{ user, loading, login: setUser, logout, sessionEnded }}>
            {children}
        </AuthContext.Provider>
    );
}
