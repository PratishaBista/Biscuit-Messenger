import { createContext, useContext, useState, useEffect, type ReactNode } from "react";
import { api } from "../services/api";

type User = {
    id: string;
    userName: string;
    fullName: string;
    profileImage: string;
    email: string;
};

interface AuthContextType {
    user: User | null;
    loading: boolean;
    login: (token: string, user: User) => void;
    logout: () => void;
}

const AuthContext = createContext<AuthContextType | undefined>(undefined);

export function AuthProvider({ children }: { children: ReactNode }) {
    const [user, setUser] = useState<User | null>(null);
    const [loading, setLoading] = useState(true);

    useEffect(() => {
        const initAuth = async () => {
            const token = localStorage.getItem("token");
            const storedUser = localStorage.getItem("user");

            if (token && storedUser) {
                setUser(JSON.parse(storedUser));
            }

            if (token) {
                try {
                    const response = await api.get("/account/me");
                    if (response.data.isSuccess) {
                        setUser(response.data.data);
                        localStorage.setItem("user", JSON.stringify(response.data.data));
                    } else {
                        handleLogout();
                    }
                } catch (error) {
                    handleLogout();
                }
            }
            setLoading(false);
        };

        initAuth();
    }, []);

    const handleLogin = (token: string, userData: User) => {
        localStorage.setItem("token", token);
        localStorage.setItem("user", JSON.stringify(userData));
        setUser(userData);
    };

    const handleLogout = () => {
        localStorage.removeItem("token");
        localStorage.removeItem("user");
        setUser(null);
    };

    return (
        <AuthContext.Provider value={{ user, loading, login: handleLogin, logout: handleLogout }}>
            {children}
        </AuthContext.Provider>
    );
}

export function useAuth() {
    const context = useContext(AuthContext);
    if (!context) {
        throw new Error("useAuth must be used within an AuthProvider");
    }
    return context;
}
