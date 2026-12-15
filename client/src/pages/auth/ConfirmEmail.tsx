import { useState } from "react";
import { useNavigate } from "react-router-dom";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { zodResolver } from "@hookform/resolvers/zod";
import { AuthLink } from "../../components/ui/AuthLink";
import { ErrorMessage } from "../../components/ui/ErrorMessage";
import { FormField } from "../../components/ui/FormField";
import { PasswordInput } from "../../components/ui/PasswordInput";
import { StatusHeader } from "../../components/ui/StatusHeader";
import { useAuth } from "../../context/auth";
import { useEmailLink } from "../../hooks/useEmailLink";
import { Layout } from "../../layout/Layout";
import { getErrorMessage } from "../../lib/errors";
import { api } from "../../services/api";

const confirmSchema = z.object({ password: z.string().min(1, "Password is required") });

type ConfirmForm = z.infer<typeof confirmSchema>;

/** Where the link in the confirmation email leads. The password proves that whoever signed up is opening it. */
export default function ConfirmEmail() {
    const navigate = useNavigate();
    const { login } = useAuth();
    const link = useEmailLink();
    const [error, setError] = useState("");
    const { register, handleSubmit, formState: { errors, isSubmitting } } = useForm<ConfirmForm>({
        resolver: zodResolver(confirmSchema),
    });

    const onSubmit = async ({ password }: ConfirmForm) => {
        setError("");
        try {
            const response = await api.post("/account/confirm-email", { ...link, password });
            login(response.data.data);
            navigate("/chat", { replace: true });
        } catch (err) {
            setError(getErrorMessage(err));
        }
    };

    return (
        <Layout centered>
            <div className="flex flex-col gap-10">
                <StatusHeader
                    title="CONFIRM_EMAIL"
                    subtitle={link ? "Enter your password to finish signing up." : "This link is incomplete. Copy all of it from the email."}
                />
                {link && (
                    <form onSubmit={handleSubmit(onSubmit)} className="space-y-8">
                        <FormField label="Password" error={errors.password?.message}>
                            <PasswordInput {...register("password")} aria-label="Password" autoComplete="current-password" autoFocus />
                        </FormField>
                        <ErrorMessage message={error} />
                        <button type="submit" disabled={isSubmitting} className="w-full btn btn-primary h-12 text-lg disabled:opacity-50">
                            {isSubmitting ? "LOADING..." : "CONFIRM"}
                        </button>
                    </form>
                )}
                <div className="flex justify-between gap-4">
                    <AuthLink to="/login">Login</AuthLink>
                    <AuthLink to="/forgot-password">Forgot password?</AuthLink>
                </div>
            </div>
        </Layout>
    );
}
