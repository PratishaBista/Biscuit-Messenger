import { useState } from "react";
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
import { newPasswordSchema } from "../../lib/password";
import { api } from "../../services/api";

const resetSchema = z.object({ newPassword: newPasswordSchema });

type ResetForm = z.infer<typeof resetSchema>;

/** Where the link in the password reset email leads. */
export default function ResetPassword() {
    const { sessionEnded } = useAuth();
    const link = useEmailLink();
    const [done, setDone] = useState(false);
    const [error, setError] = useState("");
    const { register, handleSubmit, formState: { errors, isSubmitting } } = useForm<ResetForm>({
        resolver: zodResolver(resetSchema),
        mode: "onChange",
    });

    const onSubmit = async ({ newPassword }: ResetForm) => {
        setError("");
        try {
            await api.post("/account/reset-password", { ...link, newPassword });
            sessionEnded(); // every device was signed out, this one included
            setDone(true);
        } catch (err) {
            setError(getErrorMessage(err));
        }
    };

    const subtitle = done
        ? "Password changed. All your devices were logged out."
        : link ? "Choose a new password." : "This link is incomplete. Copy all of it from the email.";

    return (
        <Layout centered>
            <div className="flex flex-col gap-10">
                <StatusHeader title="RESET_PASSWORD" subtitle={subtitle} />
                {link && !done && (
                    <form onSubmit={handleSubmit(onSubmit)} className="space-y-8">
                        <FormField label="New password" error={errors.newPassword?.message}>
                            <PasswordInput {...register("newPassword")} aria-label="New password" autoComplete="new-password" autoFocus />
                        </FormField>
                        <ErrorMessage message={error} />
                        <button type="submit" disabled={isSubmitting} className="w-full btn btn-primary h-12 text-lg disabled:opacity-50">
                            {isSubmitting ? "LOADING..." : "SAVE_PASSWORD"}
                        </button>
                    </form>
                )}
                <div className="flex justify-between gap-4">
                    <AuthLink to="/login">Login</AuthLink>
                    {!done && <AuthLink to="/forgot-password">Get a new link</AuthLink>}
                </div>
            </div>
        </Layout>
    );
}
