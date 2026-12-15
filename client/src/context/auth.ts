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
    /** Call after a successful login request; the server has already set the session cookie. */
    login: (user: User) => void;
    /** Ends the session on the server. Rejects if the server can't be reached: the user is then still signed in. */
    logout: () => Promise<void>;
    /** The server reported that the session is over (logged out in another tab, or expired). */
    sessionEnded: () => void;
}

export const AuthContext = createContext<AuthContextType | undefined>(undefined);

export function useAuth() {
    const context = useContext(AuthContext);
    if (!context) {
        throw new Error("useAuth must be used within an AuthProvider");
    }
    return context;
}
