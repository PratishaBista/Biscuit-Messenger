import { useNavigate } from "react-router-dom";
import { Layout } from "../../layout/Layout";
import { useForm, useWatch } from "react-hook-form";
import { z } from "zod";
import { zodResolver } from "@hookform/resolvers/zod";
import { api } from "../../services/api";
import { useState } from "react";
import { PasswordVisibilityToggle } from "../../components/ui/PasswordVisibilityToggle";
import { StatusHeader } from "../../components/ui/StatusHeader";
import { FormField } from "../../components/ui/FormField";
import { ErrorMessage } from "../../components/ui/ErrorMessage";
import { getErrorMessage } from "../../lib/errors";

const registerSchema = z.object({
    fullName: z.string().min(2, "Full name is required"),
    username: z.string().min(3, "Username must be at least 3 characters"),
    email: z.string().email("Valid email is required"),
    password: z.string()
        .min(8, "Password must be at least 8 characters")
        .regex(/[A-Z]/, "Must contain at least one uppercase letter")
        .regex(/[a-z]/, "Must contain at least one lowercase letter")
        .regex(/[0-9]/, "Must contain at least one number")
        .regex(/[^A-Za-z0-9]/, "Must contain at least one special character"),
});

type RegisterForm = z.infer<typeof registerSchema>;

export default function Register() {
    const navigate = useNavigate();
    const [error, setError] = useState("");
    const [showPassword, setShowPassword] = useState(false);

    const { register, handleSubmit, control, formState: { errors, isSubmitting } } = useForm<RegisterForm>({
        resolver: zodResolver(registerSchema),
        mode: "onChange"
    });

    const passwordValue = useWatch({ control, name: "password", defaultValue: "" });

    const calculateStrength = (pwd: string) => {
        let score = 0;
        if (pwd.length >= 8) score++;
        if (/[A-Z]/.test(pwd)) score++;
        if (/[a-z]/.test(pwd)) score++;
        if (/[0-9]/.test(pwd)) score++;
        if (/[^A-Za-z0-9]/.test(pwd)) score++;
        return score;
    };

    const strength = calculateStrength(passwordValue);

    const onSubmit = async (data: RegisterForm) => {
        try {
            setError("");

            const formData = new FormData();
            formData.append("fullName", data.fullName);
            formData.append("email", data.email);
            formData.append("username", data.username);
            formData.append("password", data.password);

            const response = await api.post("/account/register", formData, {
                headers: { "Content-Type": "multipart/form-data" },
            });

            if (response.data.isSuccess) {
                navigate("/login");
            } else {
                setError(typeof response.data.message === 'string' ? response.data.message : "Registration failed");
            }
        } catch (err) {
            setError(getErrorMessage(err));
        }
    };

    return (
        <Layout centered>
            <div className="flex flex-col gap-10 w-full font-pixel">
                <StatusHeader
                    title="USER_REGISTER"
                    subtitle="Create new identity profile."
                />

                <form onSubmit={handleSubmit(onSubmit)} className="space-y-6">
                    <div className="space-y-4">
                        <FormField label="Your Full Name" error={errors.fullName?.message}>
                            <input
                                {...register("fullName")}
                                className="input-field"
                            />
                        </FormField>

                        <FormField label="Username" error={errors.username?.message}>
                            <input
                                {...register("username")}
                                className="input-field"
                            />
                        </FormField>

                        <FormField label="Email Address" error={errors.email?.message}>
                            <input
                                {...register("email")}
                                type="email"
                                className="input-field"
                            />
                        </FormField>

                        <FormField
                            error={errors.password?.message}
                            label={
                                <div className="flex justify-between items-end w-full">
                                    <span>Password</span>
                                    <div className="flex gap-1 mb-1">
                                        <span className="text-[9px] font-small-pixel text-text-muted uppercase mr-1">Security Score:</span>
                                        {[1, 2, 3, 4, 5].map((level) => (
                                            <div
                                                key={level}
                                                className={`w-3 h-1.5 border border-border shadow-[inset_1px_1px_0px_0px_rgba(0,0,0,0.2)] ${strength >= level
                                                    ? strength <= 2 ? 'bg-danger shadow-[0_0_4px_#FF0000]' : strength <= 4 ? 'bg-[#FFD700] shadow-[0_0_4px_#FFD700]' : 'bg-success shadow-[0_0_4px_#00FF00]'
                                                    : 'bg-border/20'
                                                    }`}
                                            />
                                        ))}
                                    </div>
                                </div>
                            }
                        >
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
                            {isSubmitting ? "PROCESSING..." : "CREATE_ACCOUNT"}
                        </button>
                    </div>

                    <div className="text-center">
                        <button
                            type="button"
                            onClick={() => navigate("/login")}
                            className="text-text-muted hover:text-text-main transition-colors text-xs font-small-pixel underline decoration-dotted underline-offset-4 uppercase"
                        >
                            Already have account? Login.
                        </button>
                    </div>
                </form>
            </div>
        </Layout>
    );
}
