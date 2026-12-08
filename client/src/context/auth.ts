import { createContext, useContext } from "react";

export type User = {
    id: string;
    userName: string;
    fullName: string | null;
    profileImage: string | null;
    email: string | null;
};

export interface AuthContextType {
    user: User | null;
    loading: boolean;
    login: (token: string, user: User) => void;
    logout: () => void;
}

export const AuthContext = createContext<AuthContextType | undefined>(undefined);

export function useAuth() {
    const context = useContext(AuthContext);
    if (!context) {
        throw new Error("useAuth must be used within an AuthProvider");
    }
    return context;
}
