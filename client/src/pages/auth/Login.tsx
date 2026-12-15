import { isAxiosError } from "axios";
import { useNavigate } from "react-router-dom";
import { Layout } from "../../layout/Layout";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { zodResolver } from "@hookform/resolvers/zod";
import { api } from "../../services/api";
import { useState } from "react";
import { useAuth } from "../../context/auth";
import { AuthLink } from "../../components/ui/AuthLink";
import { PasswordInput } from "../../components/ui/PasswordInput";
import { ResendConfirmation } from "../../components/ui/ResendConfirmation";
import { StatusHeader } from "../../components/ui/StatusHeader";
import { FormField } from "../../components/ui/FormField";
import { ErrorMessage } from "../../components/ui/ErrorMessage";
import { getErrorMessage } from "../../lib/errors";

const loginSchema = z.object({
    identifier: z.string().min(1, "Username or Email is required"),
    password: z.string().min(1, "Password is required"),
});

type LoginForm = z.infer<typeof loginSchema>;

export default function Login() {
    const navigate = useNavigate();
    const [error, setError] = useState("");
    const [unconfirmed, setUnconfirmed] = useState<string | null>(null);
    const { login } = useAuth();

    const { register, handleSubmit, formState: { errors, isSubmitting } } = useForm<LoginForm>({
        resolver: zodResolver(loginSchema)
    });

    const onSubmit = async (data: LoginForm) => {
        try {
            setError("");
            setUnconfirmed(null);
            const response = await api.post("/account/login", {
                identifier: data.identifier,
                password: data.password
            });

            if (response.data.isSuccess) {
                login(response.data.data);
                navigate("/chat");
            } else {
                setError(response.data.message || "Login failed");
            }
        } catch (err) {
            setError(getErrorMessage(err));
            // Right password, but the email address isn't confirmed yet.
            if (isAxiosError(err) && err.response?.status === 403) setUnconfirmed(data.identifier);
        }
    };

    return (
        <Layout centered>
            <div className="flex flex-col gap-10">
                <StatusHeader
                    title="USER_LOGIN"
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
                            <PasswordInput {...register("password")} aria-label="Password" autoComplete="current-password" />
                        </FormField>
                    </div>

                    <ErrorMessage message={error} />
                    {unconfirmed && <ResendConfirmation identifier={unconfirmed} />}

                    <div className="pt-4">
                        <button
                            type="submit"
                            disabled={isSubmitting}
                            className="w-full btn btn-primary h-12 text-lg disabled:opacity-50"
                        >
                            {isSubmitting ? "LOADING..." : "LOGIN"}
                        </button>
                    </div>

                    <div className="flex justify-between gap-4">
                        <AuthLink to="/register">Register New User</AuthLink>
                        <AuthLink to="/forgot-password">Forgot password?</AuthLink>
                    </div>
                </form>
            </div>
        </Layout>
    );
}
