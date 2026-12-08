import { useNavigate } from "react-router-dom";
import { Layout } from "../../layout/Layout";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { zodResolver } from "@hookform/resolvers/zod";
import { api } from "../../services/api";
import { useState } from "react";
import { useAuth } from "../../context/AuthContext";
import { PasswordVisibilityToggle } from "../../components/ui/PasswordVisibilityToggle";
import { StatusHeader } from "../../components/ui/StatusHeader";
import { FormField } from "../../components/ui/FormField";
import { ErrorMessage } from "../../components/ui/ErrorMessage";

const loginSchema = z.object({
    identifier: z.string().min(1, "Username or Email is required"),
    password: z.string().min(1, "Password is required"),
});

type LoginForm = z.infer<typeof loginSchema>;

export default function Login() {
    const navigate = useNavigate();
    const [error, setError] = useState("");
    const [showPassword, setShowPassword] = useState(false);
    const { login } = useAuth();

    const { register, handleSubmit, formState: { errors, isSubmitting } } = useForm<LoginForm>({
        resolver: zodResolver(loginSchema)
    });

    const onSubmit = async (data: LoginForm) => {
        try {
            setError("");
            const response = await api.post("/account/login", {
                identifier: data.identifier,
                password: data.password
            });

            if (response.data.isSuccess) {
                const token = response.data.data;

                const userRes = await api.get("/account/me", {
                    headers: { Authorization: `Bearer ${token}` }
                });

                if (userRes.data.isSuccess) {
                    login(token, userRes.data.data);
                    navigate("/chat");
                }
            } else {
                setError(response.data.message || "Login failed");
            }
        } catch (err: any) {
            setError(err.response?.data?.message || err.response?.data?.error || "Connection failed.");
        }
    };

    return (
        <Layout centered>
            <div className="flex flex-col gap-10">
                <StatusHeader
                    title="USER_LOGIN.SYS"
                    subtitle="Please authenticate to continue."
                />

                <form onSubmit={handleSubmit(onSubmit)} className="space-y-8">
                    <div className="space-y-6">
                        <FormField label="Username or Email" error={errors.identifier?.message}>
                            <input
                                {...register("identifier")}
                                type="text"
                                className="input-field"
                                autoComplete="username"
                                autoFocus
                            />
                        </FormField>

                        <FormField label="Password" error={errors.password?.message}>
                            <div className="relative">
                                <input
                                    {...register("password")}
                                    type={showPassword ? "text" : "password"}
                                    className="input-field pr-12"
                                />
                                <PasswordVisibilityToggle
                                    isVisible={showPassword}
                                    onToggle={() => setShowPassword(!showPassword)}
                                />
                            </div>
                        </FormField>
                    </div>

                    <ErrorMessage message={error} />

                    <div className="pt-4">
                        <button
                            type="submit"
                            disabled={isSubmitting}
                            className="w-full btn btn-primary h-12 text-lg disabled:opacity-50"
                        >
                            {isSubmitting ? "LOADING..." : "LOGIN"}
                        </button>
                    </div>

                    <div className="text-center">
                        <button
                            type="button"
                            onClick={() => navigate("/register")}
                            className="text-text-muted hover:text-text-main transition-colors text-xs font-small-pixel underline decoration-dotted underline-offset-4 uppercase"
                        >
                            Register New User
                        </button>
                    </div>
                </form>
            </div>
        </Layout>
    );
}
