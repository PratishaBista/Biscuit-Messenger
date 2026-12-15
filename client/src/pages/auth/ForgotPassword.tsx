import { useState } from "react";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { zodResolver } from "@hookform/resolvers/zod";
import { AuthLink } from "../../components/ui/AuthLink";
import { ErrorMessage } from "../../components/ui/ErrorMessage";
import { FormField } from "../../components/ui/FormField";
import { StatusHeader } from "../../components/ui/StatusHeader";
import { Layout } from "../../layout/Layout";
import { getErrorMessage } from "../../lib/errors";
import { api } from "../../services/api";

const forgotSchema = z.object({ identifier: z.string().trim().min(1, "Username or Email is required") });

type ForgotForm = z.infer<typeof forgotSchema>;

export default function ForgotPassword() {
    const [sent, setSent] = useState(false);
    const [error, setError] = useState("");
    const { register, handleSubmit, formState: { errors, isSubmitting } } = useForm<ForgotForm>({
        resolver: zodResolver(forgotSchema),
    });

    const onSubmit = async (data: ForgotForm) => {
        setError("");
        try {
            await api.post("/account/forgot-password", data);
            setSent(true);
        } catch (err) {
            setError(getErrorMessage(err));
        }
    };

    return (
        <Layout centered>
            <div className="flex flex-col gap-10">
                <StatusHeader
                    title={sent ? "CHECK_YOUR_INBOX" : "FORGOT_PASSWORD"}
                    subtitle={sent
                        ? "If that account exists, we sent a link to its email address. It works for 1 hour."
                        : "We'll email you a link to choose a new one."}
                />
                {!sent && (
                    <form onSubmit={handleSubmit(onSubmit)} className="space-y-8">
                        <FormField label="Username or Email" error={errors.identifier?.message}>
                            <input {...register("identifier")} aria-label="Username or Email" className="input-field" autoComplete="username" autoFocus />
                        </FormField>
                        <ErrorMessage message={error} />
                        <button type="submit" disabled={isSubmitting} className="w-full btn btn-primary h-12 text-lg disabled:opacity-50">
                            {isSubmitting ? "SENDING..." : "SEND_LINK"}
                        </button>
                    </form>
                )}
                <div className="text-center">
                    <AuthLink to="/login">Back to login</AuthLink>
                </div>
            </div>
        </Layout>
    );
}
